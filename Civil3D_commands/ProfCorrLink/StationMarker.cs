using System;
using Autodesk.AutoCAD.DatabaseServices;
using Civil3D_commands.Shared;

namespace Civil3D_commands.AssociativeBreaks
{
    /// <summary>
    /// Логический маркер "разрыва" коридора.
    /// Это ЕДИНСТВЕННЫЙ источник истины. Геометрия профиля, области коридора и
    /// два прокси-объекта (в виде профиля и в плане) — лишь представления этого маркера.
    ///
    /// Разрыв коридора может быть:
    ///   - "ступенью" (IsStep = true)  -> двигает и границу области, и пару PVI профиля;
    ///   - простой рубкой (IsStep = false) на ровном участке -> двигает только границу области.
    /// </summary>
    public class StationMarker : IBreakTarget
    {
        /// <summary>Что лежит в записи: сам маркер или активная связь.</summary>
        public enum RecordKind { Marker = 0, Link = 1 }

        /// <summary>
        /// Чем маркер служит коридору.
        ///
        /// <see cref="MarkerRole.Break"/> — разрыв между двумя участками: двигает
        /// общую границу пары и (если это ступень) пару PVI профиля.
        ///
        /// <see cref="MarkerRole.Start"/> и <see cref="MarkerRole.End"/> — концы
        /// коридора: двигают начало первой области и конец последней. Механика
        /// та же, что у разрыва, но соседа с другой стороны нет — значит, нет
        /// ни микроразрыва, ни ступени: поднимать «весь профиль правее» за
        /// пределами коридора не над чем.
        ///
        /// <see cref="MarkerRole.Split"/> — смена отметки (MSE_BOTTOMSTEP): коридор
        /// на этом пикете разделён на ДВЕ базовые линии с двумя профилями. Левая
        /// часть (<see cref="ProfileHandle"/>) кончается на S − полузазор, правая
        /// (<see cref="NextProfileHandle"/>) начинается на S + полузазор и лежит
        /// на <see cref="StepHeight"/> выше или ниже. От ступени отличается тем,
        /// что профиль не ломается, а режется на два самостоятельных.
        /// </summary>
        public enum MarkerRole { Break = 0, Start = 1, End = 2, Split = 3 }

        // Тег и версия формата записи. До их появления запись начиналась сразу
        // с Guid, и отличить свою запись от чужой было нельзя вообще: чтение
        // падало на первом же поле, а исключение гасилось вызывающим кодом —
        // маркер молча исчезал. Прежние записи читаются позиционным путём.
        private const string Tag = "RWBREAK";
        // 2 — собственный микроразрыв у каждого разрыва.
        // 3 — роль маркера: разрыв или конец коридора.
        // 4 — смена отметки: хэндл правого профиля.
        private const int FormatVersion = 4;

        /// <summary>
        /// Вид записи. LinkStore хранит связь этим же классом (заполнены только
        /// четыре хэндла), и по содержимому одно от другого не отличается —
        /// поэтому вид пишется в запись явно.
        /// </summary>
        public RecordKind Kind { get; set; } = RecordKind.Marker;

        /// <summary>Постоянный идентификатор маркера (переживает save/open).</summary>
        public Guid Id { get; set; } = Guid.NewGuid();

        /// <summary>Пикет (станция вдоль оси/профиля), на котором стоит разрыв.</summary>
        public double Station { get; set; }

        /// <summary>
        /// Разрыв это или конец коридора. Концы двигают крайнюю область
        /// и ступенью быть не могут — см. <see cref="MarkerRole"/>.
        /// </summary>
        public MarkerRole Role { get; set; } = MarkerRole.Break;

        /// <summary>Концевая граница коридора — её нельзя ни удалить, ни сделать ступенью.</summary>
        public bool IsTerminal => Role == MarkerRole.Start || Role == MarkerRole.End;

        /// <summary>
        /// Смена отметки: коридор разделён на две базовые линии. Ступенью в смысле
        /// <see cref="IsStep"/> не бывает — высота лежит в <see cref="StepHeight"/>
        /// как сдвиг правого профиля, а PVI левого не трогаются.
        /// </summary>
        public bool IsSplit => Role == MarkerRole.Split;

        /// <summary>true — это ступень профиля; false — рубка на ровном участке.</summary>
        public bool IsStep { get; set; }

        /// <summary>
        /// Высота ступени со знаком. Знак определяет направление скачка ПО ХОДУ пикетажа:
        /// положительное — вверх, отрицательное — вниз. Для не-ступени = 0.
        /// </summary>
        public double StepHeight { get; set; }

        /// <summary>Базовая отметка ровного участка перед ступенью (для размещения прокси по вертикали).</summary>
        public double BaseElevation { get; set; }

        /// <summary>
        /// Микроразрыв: полная ширина зазора между соседними участками коридора.
        /// Левый кончается на S − Gap/2, правый начинается на S + Gap/2, туда же
        /// становится пара PVI ступени — поэтому вертикаль профиля и стык
        /// областей это одно место.
        ///
        /// Своё значение у каждого разрыва: один стык бывает нужно сделать
        /// плотнее другого. Раньше зазор был константой в коде.
        /// </summary>
        public double Gap { get; set; } = ProfileGeometryOps.DefaultGap;

        /// <summary>
        /// Полузазор — то, на что расходится каждая сторона. Всегда в разумных
        /// пределах: значение из чертежа могли поправить руками, а нулевой или
        /// отрицательный зазор схлопнул бы участки.
        /// </summary>
        public double HalfGap
        {
            // У смены отметки зазора нет: обе части стыкуются ровно на пикете.
            get { return IsSplit ? 0.0 : ProfileGeometryOps.SanitizeGap(Gap) / 2.0; }
        }

        /// <summary>Слой прокси-объектов.</summary>
        public string Layer { get; set; } = "0";

        // --- Связи с объектами чертежа. Храним Handle, а не ObjectId: Handle стабилен между сессиями. ---
        public Handle ProfileHandle { get; set; }      // Profile (продольный профиль-основание)

        /// <summary>
        /// Только у <see cref="MarkerRole.Split"/>: профиль ПРАВОЙ части коридора
        /// (левая — <see cref="ProfileHandle"/>). У прочих ролей пусто.
        /// </summary>
        public Handle NextProfileHandle { get; set; }
        public Handle ProfileViewHandle { get; set; }  // ProfileView
        public Handle AlignmentHandle { get; set; }    // Alignment (ось — для плана)
        public Handle CorridorHandle { get; set; }     // Corridor
        public Handle ProfileProxyHandle { get; set; } // Line в виде профиля
        public Handle PlanProxyHandle { get; set; }    // Line в плане (ортогональ оси)

        // --- Пара областей коридора, которые разводит этот разрыв. ---
        // RegionGUID стабилен: переживает и перестановку границ, и Split соседей.
        // Пусто — привязка ещё не установлена (новый маркер, чертёж от прежней версии);
        // тогда ProfileGeometryOps восстанавливает её по геометрии.
        public Guid LeftRegionId { get; set; } = Guid.Empty;
        public Guid RightRegionId { get; set; } = Guid.Empty;

        /// <summary>Сериализация в ResultBuffer для хранения в Xrecord словаря чертежа.</summary>
        public ResultBuffer ToResultBuffer()
        {
            return ToResultBuffer(Kind);
        }

        /// <summary>То же, но вид записи задаётся явно (нужно LinkStore).</summary>
        public ResultBuffer ToResultBuffer(RecordKind kind)
        {
            return new ResultBuffer(
                new TypedValue((int)DxfCode.Text, Tag),
                new TypedValue((int)DxfCode.Int32, FormatVersion),
                new TypedValue((int)DxfCode.Int16, (short)kind),
                new TypedValue((int)DxfCode.Text, Id.ToString("N")),
                new TypedValue((int)DxfCode.Real, Station),
                new TypedValue((int)DxfCode.Int16, IsStep ? (short)1 : (short)0),
                new TypedValue((int)DxfCode.Real, StepHeight),
                new TypedValue((int)DxfCode.Real, BaseElevation),
                new TypedValue((int)DxfCode.Text, Layer ?? "0"),
                new TypedValue((int)DxfCode.Text, MseHandles.ToText(ProfileHandle)),
                new TypedValue((int)DxfCode.Text, MseHandles.ToText(ProfileViewHandle)),
                new TypedValue((int)DxfCode.Text, MseHandles.ToText(AlignmentHandle)),
                new TypedValue((int)DxfCode.Text, MseHandles.ToText(CorridorHandle)),
                new TypedValue((int)DxfCode.Text, MseHandles.ToText(ProfileProxyHandle)),
                new TypedValue((int)DxfCode.Text, MseHandles.ToText(PlanProxyHandle)),
                new TypedValue((int)DxfCode.Text, LeftRegionId.ToString("N")),
                new TypedValue((int)DxfCode.Text, RightRegionId.ToString("N")),
                // формат 2
                new TypedValue((int)DxfCode.Real, Gap),
                // формат 3
                new TypedValue((int)DxfCode.Int16, (short)Role),
                // формат 4
                new TypedValue((int)DxfCode.Text, MseHandles.ToText(NextProfileHandle)));
        }

        /// <summary>
        /// Чтение терпимо и к формату, и к длине: записи без тега (прежний формат)
        /// читаются позиционно, записи без привязки к областям — тоже, привязка
        /// остаётся пустой и восстанавливается по геометрии.
        ///
        /// Бросает, если запись не наша или сделана более новой версией плагина:
        /// молча принять такую за пустую — значит потерять её при следующей записи.
        /// </summary>
        public static StationMarker FromResultBuffer(ResultBuffer rb)
        {
            TypedValue[] v = rb.AsArray();
            if (v.Length == 0)
                throw new InvalidOperationException(MseLoc.T("Empty break record."));

            var m = new StationMarker();
            int i = 0;

            bool tagged = v[0].TypeCode == (int)DxfCode.Text &&
                          string.Equals(v[0].Value.ToString(), Tag, StringComparison.Ordinal);

            if (tagged)
            {
                i = 1;
                int format = Convert.ToInt32(v[i++].Value);
                if (format < 1 || format > FormatVersion)
                    throw new InvalidOperationException(
                        MseLoc.F("The break record was written by a newer plugin version (format {0}).", format));

                m.Kind = Convert.ToInt16(v[i++].Value) == (short)RecordKind.Link
                    ? RecordKind.Link
                    : RecordKind.Marker;
            }
            else
            {
                // Прежний формат начинался с Guid маркера. Всё остальное — чужая запись.
                Guid probe;
                if (v[0].TypeCode != (int)DxfCode.Text ||
                    !Guid.TryParseExact(v[0].Value.ToString(), "N", out probe))
                    throw new InvalidOperationException(MseLoc.T("Foreign record in the breaks dictionary."));
            }

            m.Id = Guid.ParseExact(v[i++].Value.ToString(), "N");
            m.Station = Convert.ToDouble(v[i++].Value);
            m.IsStep = Convert.ToInt16(v[i++].Value) != 0;
            m.StepHeight = Convert.ToDouble(v[i++].Value);
            m.BaseElevation = Convert.ToDouble(v[i++].Value);
            m.Layer = v[i++].Value.ToString();
            m.ProfileHandle = MseHandles.Parse(v[i++].Value.ToString());
            m.ProfileViewHandle = MseHandles.Parse(v[i++].Value.ToString());
            m.AlignmentHandle = MseHandles.Parse(v[i++].Value.ToString());
            m.CorridorHandle = MseHandles.Parse(v[i++].Value.ToString());
            m.ProfileProxyHandle = MseHandles.Parse(v[i++].Value.ToString());
            m.PlanProxyHandle = MseHandles.Parse(v[i++].Value.ToString());

            if (v.Length > i + 1)
            {
                m.LeftRegionId = ParseGuid(v[i++].Value.ToString());
                m.RightRegionId = ParseGuid(v[i++].Value.ToString());
            }

            // Формат 2. В записях формата 1 зазора нет — берётся значение
            // по умолчанию, то самое, что раньше было константой.
            if (v.Length > i)
                m.Gap = ProfileGeometryOps.SanitizeGap(Convert.ToDouble(v[i++].Value));

            // Формат 3. В записях формата 1–2 ролей не было вовсе: всё, что
            // там лежит, — разрывы, и концевые границы к ним потом добавятся.
            if (v.Length > i)
                m.Role = ParseRole(Convert.ToInt16(v[i++].Value));

            // Формат 4: правый профиль смены отметки.
            if (v.Length > i)
                m.NextProfileHandle = MseHandles.Parse(v[i++].Value.ToString());

            // Концевая граница ступенью быть не может. Проверка здесь, а не
            // только при вводе: запись в чертеже могли поправить руками.
            if (m.IsTerminal) { m.IsStep = false; m.StepHeight = 0.0; }

            // У смены отметки StepHeight — сдвиг правого профиля, а не ступень.
            if (m.IsSplit) m.IsStep = false;

            return m;
        }

        /// <summary>Неизвестная роль — это разрыв: так вела себя любая запись до формата 3.</summary>
        private static MarkerRole ParseRole(short value)
        {
            if (value == (short)MarkerRole.Start) return MarkerRole.Start;
            if (value == (short)MarkerRole.End) return MarkerRole.End;
            if (value == (short)MarkerRole.Split) return MarkerRole.Split;
            return MarkerRole.Break;
        }

        private static Guid ParseGuid(string s) =>
            Guid.TryParseExact(s, "N", out Guid g) ? g : Guid.Empty;

        /// <summary>Помогает реактору отличить, какой из двух прокси был задет.</summary>
        public bool OwnsProxy(Handle h) => h == ProfileProxyHandle || h == PlanProxyHandle;
    }
}
