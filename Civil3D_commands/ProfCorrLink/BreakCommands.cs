using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Civil3D_commands.Shared;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(Civil3D_commands.AssociativeBreaks.BreakCommands))]
[assembly: CommandClass(typeof(Civil3D_commands.AssociativeBreaks.BreakCommands))]

namespace Civil3D_commands.AssociativeBreaks
{
    public partial class BreakCommands : IExtensionApplication
    {
        private static BreakGripOverrule _gripOverrule;
        private static BreakArrowOverrule _arrowOverrule;

        // ------------------------------------------------------------------
        //  ЖИЗНЕННЫЙ ЦИКЛ
        // ------------------------------------------------------------------
        public void Initialize()
        {
            _gripOverrule = new BreakGripOverrule();
            Overrule.AddOverrule(RXObject.GetClass(typeof(Line)), _gripOverrule, false);

            // Стрелки на прокси: отдельный оверрул отрисовки. Падение здесь не должно
            // утащить за собой ручки и реактор — они работают и без стрелок.
            try
            {
                _arrowOverrule = new BreakArrowOverrule();
                Overrule.AddOverrule(RXObject.GetClass(typeof(Line)), _arrowOverrule, false);
            }
            catch (System.Exception)
            {
                _arrowOverrule = null;
            }

            // Перехват щелчка по стрелке: без него у прокси нет ни ручек, ни способа
            // его сдвинуть, кроме ветки «Перенести» в MSE_EDITMODE.
            try { BreakArrowMouse.Enable(); }
            catch (System.Exception) { }

            Overrule.Overruling = true;

            // Модуль облицовки вешает на Line свой оверрул ручек. Своего
            // IExtensionApplication у него быть не может — в сборке разрешён
            // один, поэтому включаем отсюда. Чужие отрезки оба оверрула
            // пропускают в base, так что соседство безопасно.
            // try/catch: падение здесь оставило бы без реактора и разрывы.
            try
            {
                FaceArr.FacingWallGrips.Enable();
            }
            catch (System.Exception)
            {
                // не смертельно: любая команда MSE_Facing* включает их сама
            }

            // Отметки разрезов на профиле: тот же приём — свой оверрул на Line
            // (опознаётся только по XData) и свой реактор, а инициализация отсюда.
            try
            {
                SectionMarks.SectionMarkGrips.Enable();
            }
            catch (System.Exception)
            {
                // не смертельно: любая команда MSE_SECTIONMARK* включает их сама
            }

            // Сбор материалов: таблицы обновляются при изменении коридора.
            try
            {
                Civil3D_commands.Quantities.QuantityReactor.Enable();
            }
            catch (System.Exception)
            {
                // не смертельно: MSE_MATERIALS и MSE_MATERIALSREFRESH включают реактор сами
            }

            // Лента: собственная вкладка «MSE Стена». Если ленты ещё нет, ждёт её появления.
            // Сбой здесь не должен ничего ронять: все команды работают и из командной строки.
            try
            {
                Civil3D_commands.Ui.MseRibbon.Create();
            }
            catch (System.Exception)
            {
                // лента — удобство, а не механика; вернуть её можно командой MSE_RIBBON
            }

            AcAp.DocumentManager.DocumentActivated    += (s, e) => AttachTo(e.Document);
            AcAp.DocumentManager.DocumentDestroyed    += (s, e) => BreakSession.DetachByFileName(e.FileName);
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            if (doc != null) AttachTo(doc);
        }

        public void Terminate()
        {
            if (_gripOverrule != null)
            {
                Overrule.RemoveOverrule(RXObject.GetClass(typeof(Line)), _gripOverrule);
                _gripOverrule.Dispose();
                _gripOverrule = null;
            }

            BreakArrowMouse.Disable();

            if (_arrowOverrule != null)
            {
                Overrule.RemoveOverrule(RXObject.GetClass(typeof(Line)), _arrowOverrule);
                _arrowOverrule.Dispose();
                _arrowOverrule = null;
            }
        }

        private static void AttachTo(Document doc)
        {
            if (doc == null) return;
            // НЕ детачим существующую сессию — иначе теряем IsEditMode и ActiveLink
            // при каждом переключении окна. Attach сам проверяет наличие сессии.
            BreakSession session = BreakSession.Attach(doc);
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                PropertySetSupport.EnsureEditPsd(doc.Database);
                PropertySetSupport.EnsureMarkerPsd(doc.Database);

                // Слои оформления приводятся к режиму сразу при открытии: иначе
                // чертёж, сохранённый с включённым режимом, открывался бы
                // с незаблокированными границами.
                BreakOverlay.ApplyState(tr, doc.Database, session != null && session.AnyEditMode);

                tr.Commit();
            }
            BreakProxyFactory.EnsureRegApp(doc.Database);

            try
            {
                SectionMarks.SectionMarkReactor.For(doc);
            }
            catch (System.Exception)
            {
                // реактор отметок не должен мешать остальным модулям
            }
        }

        // ------------------------------------------------------------------
        //  МАСТЕР: создать профиль + коридор и связать их
        // ------------------------------------------------------------------
        [CommandMethod("MSE_LINKPROFILECORRIDOR")]
        public void LinkProfileCorridor()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var db = doc.Database;
            var session = BreakSession.Current;
            var civDoc = CivilApplication.ActiveDocument;

            // 1) Вид профиля
            var pvOpt = new PromptEntityOptions(MseLoc.T("\nSelect a longitudinal profile view"));
            pvOpt.SetRejectMessage(MseLoc.T("\nA ProfileView is required"));
            pvOpt.AddAllowedClass(typeof(ProfileView), true);
            var pvRes = ed.GetEntity(pvOpt);
            if (pvRes.Status != PromptStatus.OK) return;

            // ------------------------------------------------------------------
            // Данные вида профиля нужны раньше вопросов: из них берётся
            // и подсказка по отметке, и пределы оси.
            // ------------------------------------------------------------------
            ObjectId alignmentId;
            Handle pvHandle, alHandle;
            double alStart, alEnd, elevLow, elevHigh;

            using (var tr = db.TransactionManager.StartTransaction())
            {
                var pv = (ProfileView)tr.GetObject(pvRes.ObjectId, OpenMode.ForRead);
                alignmentId = pv.AlignmentId;
                pvHandle = pv.Handle;
                elevLow = pv.ElevationMin;
                elevHigh = pv.ElevationMax;

                var al = (Alignment)tr.GetObject(alignmentId, OpenMode.ForRead);
                alHandle = al.Handle;
                alStart = al.StartingStation;
                alEnd = al.EndingStation;
                tr.Commit();
            }

            // 2) Новый коридор или существующий?
            var corrKw = new PromptKeywordOptions(
                MseLoc.T("\nCorridor: create a new one or select an existing one?"));
            // Первый параметр — глобальное имя (латиницей, оно же возвращается
            // в StringResult), второй и третий — то, что показано и вводится.
            // Латиница во втором параметре ломает ввод: AutoCAD отвергает
            // показанное русское слово как неправильное ключевое.
            corrKw.Keywords.Add("Create", MseLoc.T("Create"), MseLoc.T("Create"));
            corrKw.Keywords.Add("Select", MseLoc.T("Select"), MseLoc.T("Select"));
            corrKw.Keywords.Default = "Create";
            var corrKwRes = ed.GetKeywords(corrKw);
            if (corrKwRes.Status != PromptStatus.OK) return;
            bool createNew = corrKwRes.StringResult == "Create";

            // 3) Имя нового коридора ИЛИ выбор существующего
            string corrName = null;
            ObjectId existingCorrId = ObjectId.Null;

            // Профиль существующей базовой линии. Не пуст — мастер ничего
            // не создаёт и об отметке не спрашивает.
            ObjectId existingProfileId = ObjectId.Null;
            string existingBaselineName = null;

            if (createNew)
            {
                var nameRes = ed.GetString(MseLoc.T("\nName of the new corridor"));
                if (nameRes.Status != PromptStatus.OK) return;
                corrName = nameRes.StringResult;
            }
            else
            {
                // Список, а не указание мышью: коридор — объект во весь план,
                // ткнуть в него надо попасть по звену, а два коридора рядом
                // ещё и перекрывают друг друга. По имени же он выбирается
                // однозначно, и видно сразу все, какие есть в чертеже.
                existingCorrId = PickCorridorFromList(ed, db, civDoc);
                if (existingCorrId.IsNull) return;

                // У существующего коридора базовая линия уже построена по своему
                // профилю — берём его, вместо того чтобы городить второй.
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    if (!TryPickBaselineProfile(tr, ed, existingCorrId, alignmentId,
                                                out existingProfileId, out existingBaselineName))
                        existingProfileId = ObjectId.Null;
                    tr.Commit();
                }

                if (existingProfileId.IsNull)
                    ed.WriteMessage(
                        MseLoc.T("\nThis corridor has no baseline on the alignment of the selected profile view.\nA flat base profile will be created and a new baseline added."));
            }

            // 4) Отметка ПЛОСКОГО ПРОФИЛЯ-ОСНОВАНИЯ — только если его вообще
            //    нужно создавать. Коридор строится по нему, а разрывы потом
            //    режут в нём ступени, поэтому отметка задаёт исходный уровень
            //    всей стены. По умолчанию — середина вида, чтобы профиль
            //    заведомо оказался в видимой части.
            double baseElevation = Math.Round((elevLow + elevHigh) / 2.0, 3);

            if (existingProfileId.IsNull)
            {
                var elOpt = new PromptDoubleOptions(
                    MseLoc.T("\nElevation of the flat base profile (the corridor will be built on it)"))
                {
                    DefaultValue = baseElevation,
                    UseDefaultValue = true,
                    AllowNegative = true,
                    AllowZero = true
                };
                elOpt.Keywords.Add("Pick", MseLoc.T("Pick"), MseLoc.T("Pick"));
                elOpt.AppendKeywordsToMessage = true;

                var elRes = ed.GetDouble(elOpt);

                if (elRes.Status == PromptStatus.Keyword && elRes.StringResult == "Pick")
                {
                    var ptRes = ed.GetPoint(MseLoc.T("\nPick a point in the profile view at the desired elevation"));
                    if (ptRes.Status != PromptStatus.OK) return;

                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        var pv = (ProfileView)tr.GetObject(pvRes.ObjectId, OpenMode.ForRead);
                        double st, el;
                        if (MseGeometry.TryStationInProfileView(pv, ptRes.Value, out st, out el))
                            baseElevation = el;
                        else
                            ed.WriteMessage(MseLoc.T("\nPoint is outside the profile view - the default elevation is kept."));
                        tr.Commit();
                    }
                }
                else if (elRes.Status == PromptStatus.OK)
                {
                    baseElevation = elRes.Value;
                }
                else return;
            }

            // 5) Конструкция (Assembly) — только при создании нового коридора.
            //    Тоже списком: конструкции стоят в стороне от плана, и найти
            //    нужную взглядом среди десятка похожих труднее, чем по имени.
            ObjectId assemblyId = ObjectId.Null;
            if (createNew)
                assemblyId = PickAssemblyFromList(ed, db, civDoc, MseLoc.T("the corridor"), true);

            // ------------------------------------------------------------------
            // Создаём профиль, коридор (если нужно), базовую линию
            // ------------------------------------------------------------------
            using (doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                ObjectId profId;
                Handle profHandle;

                if (!existingProfileId.IsNull)
                {
                    // --- Профиль уже есть: это профиль базовой линии коридора ---
                    profId = existingProfileId;
                    var existing = (Profile)tr.GetObject(profId, OpenMode.ForRead);
                    profHandle = existing.Handle;

                    ed.WriteMessage(
                        MseLoc.F("\nLinked to the existing baseline \"{0}\", profile \"{1}\". Nothing was created.", existingBaselineName, existing.Name));
                }
                else
                {
                    // --- Стиль профиля и набор меток ---
                    // Набор меток берётся пустой: иначе у каждого перелома профиля
                    // вырастает группа меток, а переломов здесь ровно столько,
                    // сколько разрывов, и подписывать их незачем.
                    ObjectId styleId = civDoc.Styles.ProfileStyles[0];
                    ObjectId labelSetId = FindEmptyLabelSet(civDoc, tr);

                    // --- Создаём плоский профиль ---
                    string profName = "Base profile_" + DateTime.Now.Ticks;

                    try
                    {
                        profId = Profile.CreateByLayout(
                            profName, alignmentId, db.LayerZero, styleId, labelSetId);
                    }
                    catch (System.Exception)
                    {
                        // Пустой набор меток не принят — берём первый из списка.
                        // Лишние метки лучше, чем несозданный профиль.
                        profId = Profile.CreateByLayout(
                            profName, alignmentId, db.LayerZero, styleId,
                            civDoc.Styles.LabelSetStyles.ProfileLabelSetStyles[0]);
                        ed.WriteMessage(
                            MseLoc.T("\nThe empty profile label set was not applied - remove the labels manually."));
                    }

                    var profile = (Profile)tr.GetObject(profId, OpenMode.ForWrite);
                    profile.PVIs.AddPVI(alStart, baseElevation);
                    profile.PVIs.AddPVI(alEnd,   baseElevation);
                    profHandle = profile.Handle;

                    // Созданный профиль обязан быть ВИДЕН в виде, иначе им
                    // нельзя пользоваться: границы разрывов ставятся по нему.
                    EnsureProfileVisible(tr, db, ed, pvRes.ObjectId, profile, baseElevation);
                }

                // --- Свойство режима редактирования ---
                PropertySetSupport.Attach(tr, profId,
                    PropertySetSupport.EnsureEditPsd(db));

                // --- Коридор ---
                ObjectId corrId;
                if (createNew)
                {
                    if (assemblyId.IsNull)
                    {
                        // Без конструкции
                        corrId = civDoc.CorridorCollection.Add(
                            corrName,
                            "Baseline",
                            alignmentId,
                            profId);
                    }
                    else
                    {
                        // С конструкцией
                        corrId = civDoc.CorridorCollection.Add(
                            corrName,
                            "Baseline",
                            alignmentId,
                            profId,
                            "Region 1",
                            assemblyId);
                    }

                    var corridor = (Corridor)tr.GetObject(corrId, OpenMode.ForWrite);
                    corridor.Rebuild();
                    ed.WriteMessage(MseLoc.F("\nCorridor \"{0}\" created.", corrName));
                }
                else
                {
                    corrId = existingCorrId;

                    // Базовую линию добавляем, только если своей подходящей
                    // у коридора не нашлось.
                    if (existingProfileId.IsNull)
                    {
                        var corridor = (Corridor)tr.GetObject(corrId, OpenMode.ForWrite);
                        corridor.Baselines.Add("Baseline", alignmentId, profId);
                        ed.WriteMessage(MseLoc.T("\nBaseline added to the existing corridor."));
                    }
                }

                // --- Запоминаем связь ---
                // Связей в чертеже может быть несколько, в том числе на одном
                // виде профиля, поэтому новая ДОБАВЛЯЕТСЯ к существующим,
                // а не заменяет их.
                var link = new BreakLink
                {
                    ProfileHandle     = profHandle,
                    ProfileViewHandle = pvHandle,
                    AlignmentHandle   = alHandle,
                    CorridorHandle    = corrId.Handle
                };
                link.ColorIndex = BreakOverlay.RandomColor(link.Id);
                link.RefreshNames(tr, db);

                // Контроллер — объект, которым связь потом выбирают мышью.
                // Место под него считается по числу связей на этом же виде:
                // иначе второй лёг бы поверх первого.
                int slot = session.Links.Count(l => l.ProfileViewHandle == pvHandle);
                BreakController.Ensure(tr, db, link, slot);

                session.AddLink(link);
                session.ActiveLink = link;

                tr.Commit();
            }

            // Связи — в чертёж: после перезапуска Civil 3D они восстановятся сами,
            // и разрывы можно будет добавлять к ним, а не создавать всё заново.
            session.SaveLinks();

            // Концы коридора — такие же перемещаемые границы, как разрывы.
            session.Manager.EnsureTerminals(session.ActiveLink);
            session.RefreshOverlay();

            // Новый профиль появляется в уже нарисованном виде только после
            // перерисовки: сам вид о добавленном профиле не узнаёт, пока его
            // не перестроят. Без этого мастер заканчивался пустым видом,
            // и профиль «пропадал» до первого ручного REGEN.
            ed.Regen();

            ed.WriteMessage(
                MseLoc.F("\nDone, link \"{0}\" created.\nTo select a link and enable editing: MSE_EDITMODE", session.ActiveLink.Label));
        }

        /// <summary>
        /// Убедиться, что только что созданный профиль будет виден в этом виде,
        /// и назвать помеху, если убрать её мы не вправе.
        ///
        /// Причин невидимости ровно три, и разделяются они здесь:
        ///  • вид показывает заданный вручную диапазон отметок, а профиль лёг
        ///    выше или ниже — диапазон расширяем, это ровно то, чего хотел
        ///    пользователь (при автоматическом режиме Civil расширит сам);
        ///  • стиль профиля не рисует линию — стиль чужой, менять его молча
        ///    нельзя, поэтому печатаем имя: подмену видно сразу;
        ///  • слой профиля выключен или заморожен — тоже сообщаем.
        /// </summary>
        internal static void EnsureProfileVisible(Transaction tr, Database db, Editor ed,
                                                 ObjectId profileViewId, Profile profile,
                                                 double elevation)
        {
            try
            {
                ed.WriteMessage(
                    MseLoc.F("\nProfile \"{0}\" created at elevation {1:F3}, style \"{2}\", layer \"{3}\".", profile.Name, elevation, profile.StyleName, profile.Layer));

                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                if (lt.Has(profile.Layer))
                {
                    var ltr = (LayerTableRecord)tr.GetObject(lt[profile.Layer], OpenMode.ForRead);
                    if (ltr.IsOff || ltr.IsFrozen)
                        ed.WriteMessage(
                            MseLoc.F("\nLayer \"{0}\" is {1} - the profile is not shown on it.", profile.Layer, (ltr.IsOff ? MseLoc.T("off") : MseLoc.T("frozen"))));
                }

                var pv = (ProfileView)tr.GetObject(profileViewId, OpenMode.ForRead);

                // При автоматическом диапазоне Civil подгонит вид под профиль сам.
                if (pv.ElevationRangeMode != ElevationRangeType.UserSpecified) return;
                if (elevation >= pv.ElevationMin && elevation <= pv.ElevationMax) return;

                // Запас в десятую диапазона: профиль ровно по краю сетки
                // совпадает с рамкой вида и читается как её часть.
                double margin = Math.Max((pv.ElevationMax - pv.ElevationMin) * 0.1, 1.0);

                pv.UpgradeOpen();
                if (elevation < pv.ElevationMin) pv.ElevationMin = elevation - margin;
                if (elevation > pv.ElevationMax) pv.ElevationMax = elevation + margin;

                ed.WriteMessage(
                    MseLoc.F("\nElevation {0:F3} was outside the displayed range of the view - the range was extended to {1:F3}..{2:F3}.", elevation, pv.ElevationMin, pv.ElevationMax));
            }
            catch (System.Exception ex)
            {
                // Видимость — не механика связи: не вышло проверить, скажем об этом.
                ed.WriteMessage(MseLoc.F("\nFailed to check profile visibility: {0}", ex.Message));
            }
        }

        // ------------------------------------------------------------------
        //  РЕЖИМ РЕДАКТИРОВАНИЯ — ЕДИНСТВЕННЫЙ ВХОД
        //
        //  Прежде правка была рассыпана по четырём командам: MSE_EDITMODE
        //  включала режим, MSE_EDITLINKS выбирала связь, MSE_EDITBREAK правила
        //  свойства разрыва, MSE_MOVEBREAK его переносила. Помнить четыре имени
        //  ради одной задачи — лишняя работа для пользователя, а перебирать их
        //  в списке команд Civil тем более.
        //
        //  Теперь вход один: MSE_EDITMODE открывает связь и держит меню, пока
        //  пользователь не выйдет. Прежние команды никуда не делись — они
        //  стали ветками этого меню (см. *Core-методы) и в любой момент могут
        //  снова получить свои [CommandMethod], если понадобятся на кнопках.
        //  Именно поэтому их тела вынесены отдельно, а не влиты в меню.
        // ------------------------------------------------------------------
        [CommandMethod("MSE_EDITMODE", CommandFlags.UsePickSet)] // выделенные до команды заливки идут в ветку «Конструкция»
        public void EditMode()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var session = BreakSession.Current;

            if (session == null) { ed.WriteMessage(MseLoc.T("\nNo session.")); return; }
            if (session.Links.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo links in the drawing - start with MSE_LINKPROFILECORRIDOR."));
                return;
            }

            // Контроллеров может не быть: связь могла прийти из чертежа прежней
            // версии или быть восстановленной по самим разрывам. Выбирать
            // нечего — значит, сначала создаём. Заодно заводим концевые границы:
            // в чертежах прежних версий их тоже нет.
            EnsureControllers(doc, session);

            int terminals = 0;
            foreach (BreakLink l in session.Links.ToList())
                terminals += session.Manager.EnsureTerminals(l);

            if (terminals > 0)
                ed.WriteMessage(MseLoc.F("\nCorridor end boundaries added: {0}.", terminals));

            ed.WriteMessage(MseLoc.T("\nDrawing links:"));
            foreach (BreakLink l in session.Links)
                ed.WriteMessage(
                    $"\n  {l.Label}{(session.IsEditMode(l.ProfileHandle) ? MseLoc.T("  [editing]") : string.Empty)}");

            // Связь одна — открываем её сразу; несколько — сперва выбор
            // контроллера, иначе непонятно, чьи границы разблокированы.
            if (session.ActiveLink == null && !PickLink(doc, session)) return;
            Activate(session, session.ActiveLink);
            ed.Regen();

            Menu(doc, session);
        }

        /// <summary>
        /// Меню режима. Крутится, пока пользователь не выйдет: за один заход
        /// обычно правят несколько границ подряд, и выходить в командную строку
        /// после каждой — те же четыре команды, только сбоку.
        /// </summary>
        private static void Menu(Document doc, BreakSession session)
        {
            var ed = doc.Editor;

            while (true)
            {
                BreakLink link = session.ActiveLink;
                if (link == null) return;

                var kw = new PromptKeywordOptions(
                    MseLoc.F("\n[{0}] What to edit? (Esc to exit, the mode stays on)", link.Label));

                // Латиницей ТОЛЬКО глобальное имя: второй и третий параметры
                // обязаны быть тем самым русским словом, которое показано.
                // Первые буквы у всех пяти разные — иначе AutoCAD не разберёт,
                // что набрано.
                kw.Keywords.Add("Links",    MseLoc.T("Link"),       MseLoc.T("Link"));
                kw.Keywords.Add("Break",    MseLoc.T("Break"),      MseLoc.T("Break"));
                kw.Keywords.Add("Move",     MseLoc.T("Move"),       MseLoc.T("Move"));
                kw.Keywords.Add("Assembly", MseLoc.T("Assembly"),   MseLoc.T("Assembly"));
                kw.Keywords.Add("Off",      MseLoc.T("Off"),        MseLoc.T("Off"));
                kw.Keywords.Add("Delete",   MseLoc.T("Delete"),     MseLoc.T("Delete"));
                // «Отметка» — смена отметки коридора (то же, что MSE_BOTTOMSTEP);
                // не «Смена»: оно начиналось бы на ту же букву, что и «Связь».
                kw.Keywords.Add("Level",    MseLoc.T("Elevation"),  MseLoc.T("Elevation"));
                // Цели всех участков коридора и перестроение (T и R - первые буквы остальных не заняты).
                kw.Keywords.Add("Targets",  MseLoc.T("Targets"),    MseLoc.T("Targets"));
                kw.Keywords.Add("Rebuild",  MseLoc.T("Rebuild"),    MseLoc.T("Rebuild"));
                kw.Keywords.Default = "Break";   // глобальное имя, не подпись

                PromptResult res = ed.GetKeywords(kw);
                if (res.Status != PromptStatus.OK) return;

                switch (res.StringResult)
                {
                    case "Links":
                        if (PickLink(doc, session))
                        {
                            Activate(session, session.ActiveLink);
                            ed.Regen();
                        }
                        break;

                    case "Break":
                        using (new BoundaryUnlock(doc, session)) EditBreakCore(doc, session);
                        break;

                    case "Move":
                        using (new BoundaryUnlock(doc, session)) MoveBreakCore(doc, session);
                        break;

                    case "Assembly":
                        using (new BoundaryUnlock(doc, session)) ChangeRegionAssemblyCore(doc, session);
                        break;

                    case "Level":
                        BottomStepMenu(doc, session);
                        break;

                    case "Targets":
                        using (new BoundaryUnlock(doc, session)) TargetsCore(doc, session);
                        break;

                    case "Rebuild":
                        RebuildCore(doc, session);
                        break;

                    case "Delete":
                        // Связи не стало — активной больше нет, и крутить меню
                        // над ней нечем: выходим, как и при «Выключить».
                        if (DeleteLinkCore(doc, session)) return;
                        break;

                    case "Off":
                        TurnOffAll(session);
                        ed.WriteMessage(
                            MseLoc.T("\nEditing is off for all links.\nRegion boundaries and assembly names are visible; boundaries are locked."));
                        ed.Regen();
                        return;
                }
            }
        }

        // ------------------------------------------------------------------
        //  УДАЛИТЬ СВЯЗЬ
        //
        //  Снимает всё, что сделала связь: разрывы (границы участков коридора
        //  склеиваются обратно, ступени в профиле убираются), прокси, заливки,
        //  подписи, георешётки и контроллер. Иначе при новой связи с тем же
        //  коридором старые участки проявлялись бы снова. Исключение — смена
        //  отметки: она режет профиль и коридор на две части, и склеивать их
        //  из удаления одной связи нельзя (MSE_EDITMODE, ветка удаления смены).
        // ------------------------------------------------------------------
        private static bool DeleteLinkCore(Document doc, BreakSession session)
        {
            var ed = doc.Editor;
            var db = doc.Database;
            BreakLink link = session.ActiveLink;
            if (link == null) return false;

            var markers = session.Store.All.Where(m => link.Covers(m)).ToList();

            var kw = new PromptKeywordOptions(
                MseLoc.F("\nDelete the link \"{0}\"? Breaks in it: {1}. Everything the link made is removed: corridor regions are merged back, profile steps are removed, fills, labels, geogrids and the controller are erased.", link.Label, markers.Count));
            kw.Keywords.Add("Yes", MseLoc.T("Yes"), MseLoc.T("Yes"));
            kw.Keywords.Add("No", MseLoc.T("No"), MseLoc.T("No"));
            kw.Keywords.Default = "No";   // необратимо, поэтому «по Enter» — отказ
            PromptResult res = ed.GetKeywords(kw);
            if (res.Status != PromptStatus.OK || res.StringResult != "Yes") return false;

            try
            {
                // Обычные разрывы снимаются штатно: области коридора склеиваются, ступени
                // профиля убираются. Концевые границы и смена отметки уходят ниже как есть.
                foreach (StationMarker m in markers.Where(x => !x.IsTerminal && !x.IsSplit).ToList())
                {
                    try { session.Manager.DeleteBreak(m.Id); }
                    catch (System.Exception ex)
                    {
                        ed.WriteMessage(MseLoc.F("\nBreak at station {0:F3} was not removed from the corridor: {1}", m.Station, ex.Message));
                    }
                }

                if (markers.Any(x => x.IsSplit))
                    ed.WriteMessage(MseLoc.T("\nThe link has an elevation change: it is not undone here (the corridor stays split into two baselines)."));

                markers = session.Store.All.Where(m => link.Covers(m)).ToList();

                // Георешётки связи — и в модели, и в виде профиля.
                try { GeogridProfile.Remove(doc, link, session); }
                catch (System.Exception) { }

                using (doc.LockDocument())
                using (session.Suspend())
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    BreakOverlay.Unlock(tr, db);

                    foreach (StationMarker m in markers)
                    {
                        foreach (Handle h in new[] { m.ProfileProxyHandle, m.PlanProxyHandle })
                        {
                            ObjectId id = Resolve(db, h);
                            if (!id.IsNull) tr.GetObject(id, OpenMode.ForWrite).Erase();
                        }

                        session.Store.Remove(m.Id);
                    }

                    BreakOverlay.Erase(tr, db, link);
                    BreakOverlay.EraseOrphans(tr, db, link);
                    BreakController.Erase(tr, db, link);
                    tr.Commit();
                }

                session.Store.SaveToDatabase(db);

                // Сначала связь выводится из сессии: SetEditMode перестраивает
                // оформление всех связей сеанса, и удаляемая успела бы нарисовать
                // его заново — осиротевшее, без владельца.
                session.RemoveLink(link);
                session.SaveLinks();   // стирает и устаревшую запись в словаре

                // Флаг режима лежит по хэндлу профиля и сам не уйдёт.
                if (session.IsEditMode(link.ProfileHandle))
                    session.SetEditMode(link.ProfileHandle, false);
                else
                    session.RefreshOverlay();
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nFailed to delete the link: {0}", ex.Message));
                return false;
            }

            ed.WriteMessage(
                MseLoc.F("\nLink \"{0}\" deleted together with everything it made.\nThe remaining links are edited via MSE_EDITMODE.", link.Label));
            ed.Regen();
            return true;
        }

        // ------------------------------------------------------------------
        //  ВЫБОР СВЯЗИ ПО КОНТРОЛЛЕРУ
        //
        //  Связей в чертеже может быть много, и командной строкой их не
        //  различить — «профиль такой-то» пользователю ничего не говорит.
        //  Поэтому у каждой связи есть контроллер: вставка рядом с видом
        //  профиля с подписью «коридор-профиль» и своим цветом.
        // ------------------------------------------------------------------
        private static bool PickLink(Document doc, BreakSession session)
        {
            var ed = doc.Editor;
            var db = doc.Database;

            // Связь одна — выбирать не из чего, и требовать щелчка незачем.
            if (session.Links.Count == 1)
            {
                session.ActiveLink = session.Links[0];
                ed.WriteMessage(MseLoc.F("\nThere is only one link in the drawing: \"{0}\".", session.ActiveLink.Label));
                return true;
            }

            var opt = new PromptEntityOptions(
                MseLoc.T("\nSelect a link controller (a block with the \"corridor-profile\" label)"));
            opt.SetRejectMessage(MseLoc.T("\nA link controller is required"));
            opt.AddAllowedClass(typeof(BlockReference), false);

            var res = ed.GetEntity(opt);
            if (res.Status != PromptStatus.OK) return false;

            BreakLink link = FindLinkByController(session, db, res.ObjectId);
            if (link == null)
            {
                ed.WriteMessage(
                    MseLoc.T("\nThis block is not listed in the model as a link controller.\nIf it is a copy of a controller, delete it: a copy controls nothing."));
                return false;
            }

            session.ActiveLink = link;
            return true;
        }

        /// <summary>
        /// Открыть связь для правки, закрыв остальные.
        ///
        /// Правится всегда одна: слои оформления общие на чертёж, и держать
        /// разблокированными границы сразу нескольких коридоров значит потерять
        /// саму защиту от случайного смещения.
        /// </summary>
        private static void Activate(BreakSession session, BreakLink link)
        {
            if (link == null) return;

            foreach (BreakLink other in session.Links.ToList())
                if (other != link && session.IsEditMode(other.ProfileHandle))
                    session.SetEditMode(other.ProfileHandle, false);

            if (!session.IsEditMode(link.ProfileHandle))
                session.SetEditMode(link.ProfileHandle, true);
        }

        /// <summary>
        /// Создать контроллеры связям, у которых их ещё нет, и обновить подписи
        /// у остальных: имена коридора и профиля пользователь мог поменять.
        /// </summary>
        private static void EnsureControllers(Document doc, BreakSession session)
        {
            try
            {
                using (doc.LockDocument())
                using (session.Suspend())
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    var db = doc.Database;
                    BreakOverlay.Unlock(tr, db);

                    var slots = new System.Collections.Generic.Dictionary<long, int>();

                    foreach (BreakLink link in session.Links)
                    {
                        long key = link.ProfileViewHandle.Value;
                        int slot;
                        slots.TryGetValue(key, out slot);
                        slots[key] = slot + 1;

                        link.RefreshNames(tr, db);
                        if (link.ColorIndex <= 0) link.ColorIndex = BreakOverlay.RandomColor(link.Id);

                        BreakController.Ensure(tr, db, link, slot);
                    }

                    BreakOverlay.ApplyState(tr, db, session.AnyEditMode);
                    tr.Commit();
                }

                session.SaveLinks();
            }
            catch (System.Exception)
            {
                // Без контроллера связь всё равно работает — выбрать её нельзя,
                // но команды с активной связью действуют по-прежнему.
            }
        }

        private static void TurnOffAll(BreakSession session)
        {
            foreach (BreakLink link in session.Links.ToList())
                if (session.IsEditMode(link.ProfileHandle))
                    session.SetEditMode(link.ProfileHandle, false);

            // Ни одна связь не правится — оформление всё равно перестраиваем:
            // надписи конструкций остаются видны и обязаны быть свежими.
            session.RefreshOverlay();
        }

        /// <summary>
        /// Связь по выбранной вставке.
        ///
        /// Guid из XData — только предварительный фильтр: у КОПИИ контроллера
        /// он ровно тот же, и по нему копия управляла бы настоящей связью.
        /// Владение проверяется по хэндлу, записанному в самой связи, — тем же
        /// правилом, что и у прокси-линий.
        /// </summary>
        private static BreakLink FindLinkByController(BreakSession session, Database db, ObjectId id)
        {
            if (id.IsNull) return null;

            Guid? tagged = null;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ent = tr.GetObject(id, OpenMode.ForRead) as Autodesk.AutoCAD.DatabaseServices.Entity;
                if (ent != null) tagged = BreakController.GetLinkId(ent);
                tr.Commit();
            }

            if (tagged == null) return null;

            BreakLink link = session.FindLink(tagged.Value);
            return link != null && link.ControllerHandle == id.Handle ? link : null;
        }

        // ------------------------------------------------------------------
        //  СОЗДАТЬ РАЗРЫВ
        // ------------------------------------------------------------------
        [CommandMethod("MSE_CREATEBREAK")]
        public void CreateBreak()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var session = BreakSession.Current;
            var link = session?.ActiveLink;
            if (link == null)
            {
                // Активной связи нет по двум разным причинам, и советы у них разные.
                ed.WriteMessage(session != null && session.Links.Count > 1 ? MseLoc.T("\nThere are several links in the drawing - pick the one you need: MSE_EDITMODE") : MseLoc.T("\nRun MSE_LINKPROFILECORRIDOR first"));
                return;
            }

            ed.WriteMessage(MseLoc.F("\nLink: \"{0}\".", link.Label));

            // Точка в виде профиля ИЛИ в плане -> пикет.
            var ptRes = ed.GetPoint(MseLoc.T("\nSpecify the break position (in the profile view or in plan)"));
            if (ptRes.Status != PromptStatus.OK) return;

            double station;
            string source;

            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var db = doc.Database;
                var pv = MseHandles.Open<ProfileView>(tr, db, link.ProfileViewHandle, OpenMode.ForRead);
                var al = MseHandles.Open<Alignment>(tr, db, link.AlignmentHandle, OpenMode.ForRead);

                if (MseGeometry.TryStationInProfileView(pv, ptRes.Value, out station))
                    source = MseLoc.T("profile view");
                else if (MseGeometry.TryStationOnAlignment(al, ptRes.Value, out station))
                    source = MseLoc.T("plan");
                else
                    source = null;

                tr.Commit();
            }

            if (source == null)
            {
                // Раньше пикет в этом случае получался NaN и доходил до AddPVI,
                // где Civil бросал «значение не попадает в ожидаемый диапазон».
                ed.WriteMessage(
                    MseLoc.T("\nThe point is neither in the profile view nor on the alignment - break not created.\nClick inside the profile view grid or near the alignment in plan."));
                return;
            }

            ed.WriteMessage(MseLoc.F("\nStation {0:F3} (source: {1}).", station, source));

            // После смены отметки (MSE_BOTTOMSTEP) у коридора несколько базовых линий,
            // по связи на каждую. Разрыв создаётся на той, чей профиль накрывает
            // пикет, — а не обязательно на активной.
            BreakLink atStation;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                atStation = LinkAtStation(tr, doc.Database, session, link, station);
                tr.Commit();
            }

            if (atStation == null)
            {
                ed.WriteMessage(
                    MseLoc.F("\nStation {0:F3} is not within any profile of this corridor - break not created.", station));
                return;
            }

            if (atStation != link)
            {
                ed.WriteMessage(MseLoc.F("\nThe station lies on the link \"{0}\" - the break is created in it.", atStation.Label));
                link = atStation;
            }

            // Ступень?
            var stepKw = new PromptKeywordOptions(MseLoc.T("\nIs this a profile step?"));
            stepKw.Keywords.Add("Yes", MseLoc.T("Yes"), MseLoc.T("Yes"));
            stepKw.Keywords.Add("No", MseLoc.T("No"), MseLoc.T("No"));
            stepKw.Keywords.Default = "Yes";   // глобальное имя, не подпись
            var stepRes = ed.GetKeywords(stepKw);
            if (stepRes.Status != PromptStatus.OK) return;
            bool isStep = stepRes.StringResult == "Yes";

            double stepH = 0;
            if (isStep)
            {
                var hRes = ed.GetDouble(MseLoc.T("\nStep height (sign: + up, - down along the station direction)"));
                if (hRes.Status != PromptStatus.OK) return;
                stepH = hRes.Value;
            }

            // Микроразрыв: по умолчанию тот же, что был константой.
            var gapOpt = new PromptDoubleOptions(MseLoc.T("\nMicro-gap between regions"))
            {
                DefaultValue = ProfileGeometryOps.DefaultGap,
                UseDefaultValue = true,
                AllowNegative = false,
                AllowZero = false
            };
            var gapRes = ed.GetDouble(gapOpt);
            if (gapRes.Status != PromptStatus.OK) return;

            var marker = new StationMarker
            {
                Station = station,
                IsStep = isStep,
                StepHeight = stepH,
                Gap = ProfileGeometryOps.SanitizeGap(gapRes.Value),
                Layer = "0",                       // АДАПТ: слой по умолчанию
                ProfileHandle = link.ProfileHandle,
                ProfileViewHandle = link.ProfileViewHandle,
                AlignmentHandle = link.AlignmentHandle,
                CorridorHandle = link.CorridorHandle
            };

            // Разрыв обязан попасть внутрь и профиля, и участка коридора: ступень
            // ставится парой PVI, и за пределами профиля Civil их не принимает.
            // Профиль существующего коридора бывает короче вида — тогда часть
            // вида для разрывов недоступна, и сказать об этом надо до, а не после.
            double lo, hi;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                bool ok = TryBreakRange(tr, doc.Database, session, marker,
                                        marker.HalfGap + BreakGripOverrule.Buffer, out lo, out hi);
                tr.Commit();

                if (!ok)
                {
                    ed.WriteMessage(MseLoc.T("\nCould not determine the profile and corridor limits - break not created."));
                    return;
                }
            }

            if (station < lo || station > hi)
            {
                ed.WriteMessage(
                    MseLoc.F("\nStation {0:F3} is outside the allowed range {1:F3}..{2:F3} (intersection of the profile and corridor region) - break not created.", station, lo, hi));
                return;
            }

            try
            {
                // Набор характеристик на прокси пишет сам оркестратор — и при
                // создании, и после каждой правки, иначе палитра врёт.
                session.Manager.CreateBreak(marker);
            }
            catch (System.Exception ex)
            {
                // Лучше внятная строка, чем окно «необработанное исключение»:
                // оно к тому же оставляет сеанс в непонятном состоянии.
                ed.WriteMessage(MseLoc.F("\nFailed to create the break: {0}", ex.Message));
                return;
            }

            ed.WriteMessage(
                MseLoc.F("\nBreak created at station {0:F3}, micro-gap {1:F4}.\nTo change properties: MSE_EDITMODE, the \"Break\" branch.", station, marker.Gap));
        }

        // ------------------------------------------------------------------
        //  УДАЛИТЬ РАЗРЫВ
        // ------------------------------------------------------------------
        [CommandMethod("MSE_DELETEBREAK")]
        public void DeleteBreak()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            var session = BreakSession.Current;
            if (session == null) return;

            using (new BoundaryUnlock(doc, session)) DeleteBreakCore(doc, session);
        }

        private static void DeleteBreakCore(Document doc, BreakSession session)
        {
            var ed = doc.Editor;

            var opt = new PromptEntityOptions(MseLoc.T("\nSelect the break proxy to delete"));
            opt.SetRejectMessage(MseLoc.T("\nA break proxy is required"));
            opt.AddAllowedClass(typeof(Line), false);
            var res = ed.GetEntity(opt);
            if (res.Status != PromptStatus.OK) return;

            Guid? id = null;
            bool tagged = false;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var ln = (Line)tr.GetObject(res.ObjectId, OpenMode.ForRead);
                tagged = BreakProxyFactory.GetMarkerGuid(ln) != null;

                // По Guid из XData разрыв не ищем: у копии прокси он тот же, и
                // удаление копии сносило бы настоящий разрыв. Владение проверяется
                // по хэндлу, записанному в модели.
                id = session.Store.GetByProxy(res.ObjectId.Handle)?.Id;
                tr.Commit();
            }

            if (id == null)
            {
                ed.WriteMessage(tagged ? MseLoc.T("\nThis line is marked as a proxy, but is not listed in the model - it looks like a copy. Delete it with a regular erase.") : MseLoc.T("\nThis is not a break proxy"));
                return;
            }

            // Конец коридора удалять нечего: он не разделяет пару участков,
            // а держит внешний край крайнего. Убрать его значит остаться
            // без ручки, которой этот край двигают.
            StationMarker target = session.Store.Get(id.Value);
            if (target != null && target.IsTerminal)
            {
                ed.WriteMessage(
                    MseLoc.T("\nThis is a corridor end boundary, not a break - it cannot be deleted.\nIt can only be dragged: it defines the edge of the outermost region."));
                return;
            }

            // Смена отметки — это два профиля и две базовые линии: удаляется склейкой
            // их обратно, тем же путём, что пункт «Удалить» команды MSE_BOTTOMSTEP.
            if (target != null && target.IsSplit)
            {
                DeleteSplitInteractive(doc, session, target);
                return;
            }

            session.Manager.DeleteBreak(id.Value);
            ed.WriteMessage(MseLoc.T("\nBreak deleted."));
        }

        // ------------------------------------------------------------------
        //  ПЕРЕНЕСТИ ГРАНИЦУ УЧАСТКОВ (jig)
        //
        //  Ручка в плане двигает линию как умеет AutoCAD, а положение границы
        //  видно только после отпускания. Здесь наоборот: пока не щёлкнули,
        //  показывается будущая граница — отрезок от курсора до его проекции
        //  на ось. Проекция идёт по нормали, поэтому отрезок перпендикулярен
        //  оси сам собой, а его конец скользит по ней.
        //
        //  Своей команды больше нет: ветка «Перенести» в MSE_EDITMODE. Тело
        //  осталось отдельным методом ровно затем, чтобы вернуть команду
        //  можно было одной строкой [CommandMethod].
        // ------------------------------------------------------------------
        private static void MoveBreakCore(Document doc, BreakSession session)
        {
            var ed = doc.Editor;

            var opt = new PromptEntityOptions(MseLoc.T("\nSelect a break proxy"));
            opt.SetRejectMessage(MseLoc.T("\nA break proxy is required"));
            opt.AddAllowedClass(typeof(Line), false);
            var res = ed.GetEntity(opt);
            if (res.Status != PromptStatus.OK) return;

            StationMarker m = session.Store.GetByProxy(res.ObjectId.Handle);
            if (m == null)
            {
                ed.WriteMessage(MseLoc.T("\nThis line is not listed in the model - not a break proxy, or a copy of one."));
                return;
            }

            MoveMarkerCore(doc, session, m);
        }

        /// <summary>
        /// Перенос границы jig'ом для уже известного маркера. Отдельно от выбора
        /// линии, потому что маркер приходит и по щелчку в стрелку прокси
        /// (<see cref="BreakArrowMouse"/>), без всякого выбора.
        /// </summary>
        internal static void MoveMarkerCore(Document doc, BreakSession session, StationMarker m)
        {
            var ed = doc.Editor;

            double station;
            bool accepted = false;

            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var al = MseHandles.Open<Alignment>(
                    tr, doc.Database, m.AlignmentHandle, OpenMode.ForRead);
                var pv = MseHandles.Open<ProfileView>(
                    tr, doc.Database, m.ProfileViewHandle, OpenMode.ForRead);

                double lo, hi;
                // Конец коридора доходит до самого края — отступа у него нет.
                double margin = m.IsTerminal ? 0.0 : m.HalfGap + BreakGripOverrule.Buffer;

                if (al == null || !TryBreakRange(tr, doc.Database, session, m, margin, out lo, out hi))
                {
                    ed.WriteMessage(MseLoc.T("\nCould not determine the alignment or region limits."));
                    tr.Commit();
                    return;
                }

                if (pv == null)
                    ed.WriteMessage(MseLoc.T("\nProfile view not found - the boundary can only be dragged in plan."));

                // Соседние разрывы тоже держат границу — те же пределы, что
                // и при перетаскивании ручки.
                var bounds = session.Store.GetMoveBounds(m, BreakGripOverrule.Buffer, lo, hi);
                lo = Math.Max(lo, bounds.min);
                hi = Math.Min(hi, bounds.max);

                // Виды равноправны: куда увели курсор, в том и ведём.
                var jig = new BreakBoundaryJig(al, pv, lo, hi, m.Station);
                PromptResult jigRes = ed.Drag(jig);

                accepted = jigRes.Status == PromptStatus.OK && jig.HasStation;
                station = jig.Station;

                tr.Commit();
            }

            if (!accepted)
            {
                ed.WriteMessage(MseLoc.T("\nMove cancelled."));
                return;
            }

            session.Manager.ApplyStationChange(m.Id, station);
                ed.WriteMessage(MseLoc.F("\nRegion boundary moved to station {0:F3}.", station));
        }

        /// <summary>
        /// Временное представление будущей границы: отрезок «курсор → его
        /// проекция на ось». Точка, за которую держится пользователь, идёт
        /// за курсором; вторая скользит по оси, оставаясь основанием
        /// перпендикуляра, — проекция на трассу и есть нормаль.
        /// </summary>
        /// <summary>
        /// Виды равноправны: тянуть границу можно и в плане, и в виде профиля,
        /// независимо от того, какой прокси выбран. Режим определяется на каждом
        /// движении мыши — по тому, попал курсор в габариты вида профиля или нет,
        /// — а показываются сразу оба представления будущей границы.
        /// </summary>
        private class BreakBoundaryJig : DrawJig
        {
            private readonly Alignment _alignment;
            private readonly ProfileView _view;

            private readonly double _lo;
            private readonly double _hi;

            // Габариты вида: по ним и распознаётся «курсор внутри вида»,
            // и рисуется вертикаль во всю его высоту.
            private readonly bool _hasBox;
            private readonly double _xLo, _xHi, _yLo, _yHi;
            private readonly double _midElevation;

            private Point3d _cursor;
            private bool _valid;
            private bool _inView;

            // Что рисуем: представление в каждом виде плюс «резинка» к курсору.
            private Point3d _profA, _profB;
            private Point3d _planA, _planB;
            private Point3d _rubberA, _rubberB;
            private bool _hasProf, _hasPlan, _hasRubber;

            public double Station { get; private set; }
            public bool HasStation { get { return _valid; } }

            public BreakBoundaryJig(Alignment alignment, ProfileView view,
                                    double lo, double hi, double startStation)
            {
                _alignment = alignment;
                _view = view;
                _lo = lo;
                _hi = hi;
                Station = startStation;

                if (view == null) return;

                _midElevation = (view.ElevationMin + view.ElevationMax) / 2.0;

                try
                {
                    Extents3d ext = view.GeometricExtents;
                    _xLo = Math.Min(ext.MinPoint.X, ext.MaxPoint.X);
                    _xHi = Math.Max(ext.MinPoint.X, ext.MaxPoint.X);
                    _yLo = Math.Min(ext.MinPoint.Y, ext.MaxPoint.Y);
                    _yHi = Math.Max(ext.MinPoint.Y, ext.MaxPoint.Y);
                    _hasBox = _xHi - _xLo > 1e-6 && _yHi - _yLo > 1e-6;
                }
                catch (System.Exception)
                {
                    _hasBox = false;
                }
            }

            protected override SamplerStatus Sampler(JigPrompts prompts)
            {
                var opt = new JigPromptPointOptions(
                    MseLoc.T("\nNew position of the region boundary - drag in plan or in the profile view (click to confirm)"));
                opt.UserInputControls =
                    UserInputControls.Accept3dCoordinates |
                    UserInputControls.NoZeroResponseAccepted;

                PromptPointResult res = prompts.AcquirePoint(opt);
                if (res.Status != PromptStatus.OK) return SamplerStatus.Cancel;

                // Без этого jig крутится вхолостую на каждом движении мыши.
                if (res.Value.DistanceTo(_cursor) < 1e-8) return SamplerStatus.NoChange;

                _cursor = res.Value;
                _inView = InsideView(_cursor);

                double station;
                bool ok = _inView
                    ? MseGeometry.TryStationInProfileView(_view, _cursor, out station)
                    : MseGeometry.TryStationOnAlignment(_alignment, _cursor, out station);

                if (ok)
                {
                    Station = MseGeometry.Clamp(station, _lo, _hi);
                    BuildPreview();
                }

                _valid = ok && (_hasProf || _hasPlan);
                return SamplerStatus.OK;
            }

            /// <summary>Курсор в габаритах вида профиля — значит ведём по профилю.</summary>
            private bool InsideView(Point3d p)
            {
                if (!_hasBox) return false;
                return p.X >= _xLo && p.X <= _xHi && p.Y >= _yLo && p.Y <= _yHi;
            }

            /// <summary>
            /// Оба представления строятся из одного пикета, поэтому разъехаться
            /// не могут: подвели курсор в плане — вертикаль в профиле уже там же.
            /// </summary>
            private void BuildPreview()
            {
                _hasProf = false;
                _hasPlan = false;
                _hasRubber = false;

                if (_view != null && _hasBox)
                {
                    Point3d anchor;
                    if (MseGeometry.TryPointInProfileView(_view, Station, _midElevation, out anchor))
                    {
                        _profA = new Point3d(anchor.X, _yLo, 0.0);
                        _profB = new Point3d(anchor.X, _yHi, 0.0);
                        _hasProf = true;
                    }
                }

                if (_alignment != null)
                {
                    Point3d[] pts = BreakProxyFactory.PlanPoints(_alignment, Station);
                    if (pts != null)
                    {
                        _planA = pts[0];
                        _planB = pts[1];
                        _hasPlan = true;

                        // В плане «резинка» от оси к курсору показывает, что
                        // именно сносится на ось. В виде профиля она не нужна:
                        // там курсор и так стоит на будущей границе.
                        if (!_inView)
                        {
                            _rubberA = pts[0];
                            _rubberB = _cursor;
                            _hasRubber = true;
                        }
                    }
                }
            }

            protected override bool WorldDraw(Autodesk.AutoCAD.GraphicsInterface.WorldDraw draw)
            {
                // Курсор увели туда, где пикет не определяется — показывать
                // нечего, но jig продолжает работать: вернётся, и картинка появится.
                if (!_valid) return true;

                if (_hasProf) draw.Geometry.WorldLine(_profA, _profB);
                if (_hasPlan) draw.Geometry.WorldLine(_planA, _planB);
                if (_hasRubber) draw.Geometry.WorldLine(_rubberA, _rubberB);

                return true;
            }
        }

        // ------------------------------------------------------------------
        //  ИЗМЕНИТЬ СВОЙСТВА РАЗРЫВА
        //  До этого свойства задавались только при создании и потом не менялись.
        //  Своей команды больше нет: ветка «Разрыв» в MSE_EDITMODE.
        // ------------------------------------------------------------------
        private static void EditBreakCore(Document doc, BreakSession session)
        {
            var ed = doc.Editor;

                var opt = new PromptEntityOptions(MseLoc.T("\nSelect a break proxy"));
                opt.SetRejectMessage(MseLoc.T("\nA break proxy is required"));
            opt.AddAllowedClass(typeof(Line), false);
            var res = ed.GetEntity(opt);
            if (res.Status != PromptStatus.OK) return;

            StationMarker m = session.Store.GetByProxy(res.ObjectId.Handle);
            if (m == null)
            {
                ed.WriteMessage(MseLoc.T("\nThis line is not listed in the model - not a break proxy, or a copy of one."));
                return;
            }

            // У конца коридора нет ни ступени, ни микроразрыва — спрашивать
            // о них нечего, а участок рядом только один.
            if (m.IsTerminal) { EditTerminalCore(doc, session, m); return; }

            // Смена отметки: вместо ступени — высота, плюс конструкции участков по обе
            // стороны (они лежат в РАЗНЫХ базовых линиях).
            if (m.IsSplit) { EditSplitCore(doc, session, m); return; }

            ed.WriteMessage(
                MseLoc.F("\nBreak at station {0:F3}: step={1}, micro-gap={2:F4}", m.Station, (m.IsStep ? m.StepHeight.ToString("F3") : MseLoc.T("none")), m.Gap));

            // Ключевые слова латиницей с русскими подписями: кириллицу
            // не ввести при английской раскладке.
            var stepKw = new PromptKeywordOptions(MseLoc.T("\nProfile step?"));
            stepKw.Keywords.Add("Yes", MseLoc.T("Yes"), MseLoc.T("Yes"));
            stepKw.Keywords.Add("No", MseLoc.T("No"), MseLoc.T("No"));
            stepKw.Keywords.Default = m.IsStep ? "Yes" : "No";   // глобальное имя
            var stepRes = ed.GetKeywords(stepKw);
            if (stepRes.Status != PromptStatus.OK) return;
            bool isStep = stepRes.StringResult == "Yes";

            double stepH = m.StepHeight;
            if (isStep)
            {
                var hOpt = new PromptDoubleOptions(
                    MseLoc.T("\nStep height (sign: + up, - down along the station direction)"))
                {
                    DefaultValue = m.StepHeight == 0.0 ? 1.0 : m.StepHeight,
                    UseDefaultValue = true,
                    AllowNegative = true,
                    AllowZero = true
                };
                var hRes = ed.GetDouble(hOpt);
                if (hRes.Status != PromptStatus.OK) return;
                stepH = hRes.Value;
            }

            var gapOpt = new PromptDoubleOptions(
                MseLoc.F("\nMicro-gap between regions ({0}..{1})", ProfileGeometryOps.MinGap, ProfileGeometryOps.MaxGap))
            {
                DefaultValue = m.Gap,
                UseDefaultValue = true,
                AllowNegative = false,
                AllowZero = false
            };
            var gapRes = ed.GetDouble(gapOpt);
            if (gapRes.Status != PromptStatus.OK) return;

            double gap = ProfileGeometryOps.SanitizeGap(gapRes.Value);
            if (Math.Abs(gap - gapRes.Value) > 1e-12)
                ed.WriteMessage(MseLoc.F("\nMicro-gap adjusted to the allowed value: {0:F4}", gap));

            // Конструкции соседних участков. «Предыдущий» и «следующий» —
            // по ходу пикетажа, то есть те же левый и правый, что у границы.
            string leftName, rightName;
            string leftAsmName, rightAsmName;

            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                Baseline bl = session.GetBaseline(tr, m);
                ProfileGeometryOps.DescribeRegions(bl, m, out leftName, out rightName);

                // Нынешние конструкции — чтобы окно подсветило то, что стоит
                // сейчас: подтвердить прежнее должно быть так же легко,
                // как выбрать другое.
                leftAsmName = AssemblyNameOf(tr, bl, m.LeftRegionId);
                rightAsmName = AssemblyNameOf(tr, bl, m.RightRegionId);
                tr.Commit();
            }

            ObjectId leftAsm = AskAssembly(
                doc, MseLoc.F("the previous region \"{0}\"", leftName), leftAsmName);
            ObjectId rightAsm = AskAssembly(
                doc, MseLoc.F("the next region \"{0}\"", rightName), rightAsmName);

            session.Manager.ApplyProperties(m.Id, isStep, stepH, gap, leftAsm, rightAsm);
            ed.WriteMessage(MseLoc.T("\nBreak properties changed, the corridor is rebuilt."));
        }

        /// <summary>
        /// Правка концевой границы коридора. Менять здесь можно ровно одно —
        /// конструкцию того единственного участка, который к ней примыкает.
        /// Пикет правится ручкой или веткой «Перенести», как и у разрыва.
        /// </summary>
        private static void EditTerminalCore(Document doc, BreakSession session, StationMarker m)
        {
            var ed = doc.Editor;
            bool isStart = m.Role == StationMarker.MarkerRole.Start;

            string regionName;
            string assemblyName;

            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                Baseline bl = session.GetBaseline(tr, m);
                string left, right;
                ProfileGeometryOps.DescribeRegions(bl, m, out left, out right);
                regionName = isStart ? right : left;

                assemblyName = AssemblyNameOf(
                    tr, bl, isStart ? m.RightRegionId : m.LeftRegionId);
                tr.Commit();
            }

            ed.WriteMessage(
                MseLoc.F("\n{0} of the corridor at station {1:F3} ({2}), region \"{3}\".\nThere is no step or micro-gap at a corridor end; edit the station with the grip or the \"Move\" branch.", (isStart ? MseLoc.T("Start") : MseLoc.T("End")), m.Station, BreakOverlay.FormatStation(m.Station), regionName));

            ObjectId assembly = AskAssembly(doc, MseLoc.F("region \"{0}\"", regionName), assemblyName);
            if (assembly.IsNull) { ed.WriteMessage(MseLoc.T("\nNothing changed.")); return; }

            // Конструкция назначается той стороне, с которой участок и лежит.
            session.Manager.ApplyProperties(
                m.Id, false, 0.0, m.Gap,
                isStart ? ObjectId.Null : assembly,
                isStart ? assembly : ObjectId.Null);

            ed.WriteMessage(MseLoc.T("\nRegion assembly changed, the corridor is rebuilt."));
        }

        // ------------------------------------------------------------------
        //  КОНСТРУКЦИЯ НА УЧАСТКЕ
        //
        //  Участок выбирается щелчком по СВОЕЙ ЗАЛИВКЕ — тому единственному,
        //  что у области коридора есть в виде профиля. Через разрыв до участка
        //  тоже можно добраться («слева» и «справа» в ветке «Разрыв»), но там
        //  он называется косвенно, и крайние участки достаются только через
        //  концевую границу. Здесь пользователь показывает пальцем ровно ту
        //  полосу, которую видит.
        //
        //  Guid области записан в XData самой заливки: у области нет своей
        //  геометрии в виде, а координаты полосы уезжают при каждом переносе
        //  границы — искать «по пикету» значило бы промахиваться.
        // ------------------------------------------------------------------
        private static void ChangeRegionAssemblyCore(Document doc, BreakSession session)
        {
            var ed = doc.Editor;
            var db = doc.Database;

            BreakLink active = session.ActiveLink;
            if (active == null) { ed.WriteMessage(MseLoc.T("\nNo active link.")); return; }

            // Несколько участков сразу: рамкой или щелчками по заливкам; выделенные до
            // команды тоже берутся. Чужие штриховки фильтр не пускает, а заливки без метки
            // участка и копии отсеиваются ниже с объяснением.
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "HATCH") });
            ObjectId[] picked = null;

            PromptSelectionResult implied = ed.SelectImplied();
            if (implied.Status == PromptStatus.OK && implied.Value != null)
            {
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    picked = implied.Value.GetObjectIds()
                        .Where(id => id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Hatch))))
                        .ToArray();
                    tr.Commit();
                }
                ed.SetImpliedSelection(new ObjectId[0]);
            }

            if (picked == null || picked.Length == 0)
            {
                var opt = new PromptSelectionOptions
                {
                    MessageForAdding = MseLoc.T("\nSelect the fills of the regions whose assembly is to be changed (one or several)")
                };
                PromptSelectionResult res = ed.GetSelection(opt, filter);
                if (res.Status != PromptStatus.OK) return;
                picked = res.Value.GetObjectIds();
            }

            // Участки по связям; Guid области записан в XData заливки.
            var byLink = new Dictionary<BreakLink, HashSet<Guid>>();
            int notFill = 0, copies = 0;

            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in picked)
                {
                    // Entity есть и в AutoCAD, и в Civil — здесь нужна автокадовская.
                    var ent = tr.GetObject(id, OpenMode.ForRead) as Autodesk.AutoCAD.DatabaseServices.Entity;
                    Guid? linkId = ent == null ? null : BreakOverlay.GetOverlayLinkId(ent);
                    Guid? regionId = ent == null ? null : BreakOverlay.GetOverlayRegionId(ent);
                    if (linkId == null || regionId == null) { notFill++; continue; }

                    // Владение — по хэндлу из модели, а не по Guid из XData: у КОПИИ
                    // заливки Guid ровно тот же, и копия правила бы настоящий участок.
                    BreakLink owner = session.FindLink(linkId.Value);
                    if (owner == null || !owner.OverlayHandles.Contains(id.Handle)) { copies++; continue; }

                    HashSet<Guid> set;
                    if (!byLink.TryGetValue(owner, out set)) byLink[owner] = set = new HashSet<Guid>();
                    set.Add(regionId.Value);
                }
                tr.Commit();
            }

            if (notFill > 0)
                ed.WriteMessage(MseLoc.F(
                    "\nSkipped hatches that are not region fills: {0}.\nIf the strips were drawn by an earlier version, they have no region tag yet: rebuild the overlay with MSE_REFRESHBREAKS.",
                    notFill));
            if (copies > 0)
                ed.WriteMessage(MseLoc.F(
                    "\nSkipped fills not listed in the model (copies): {0}. Delete them: a copy controls nothing.", copies));
            if (byLink.Count == 0) { ed.WriteMessage(MseLoc.T("\nNo region fills selected.")); return; }

            // Имена участков и их нынешние конструкции — чтобы пользователь видел, что меняет.
            var names = new List<string>();
            var current = new HashSet<string>(StringComparer.Ordinal);
            int stale = 0;

            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (var pair in byLink)
                {
                    // Заливка чужой связи — правим ту связь, которой полоса принадлежит.
                    if (pair.Key != active)
                        ed.WriteMessage(MseLoc.F("\nSome strips belong to the link \"{0}\" - editing it.", pair.Key.Label));

                    Baseline bl = session.GetBaseline(tr, pair.Key);
                    var found = new HashSet<Guid>();
                    if (bl != null)
                    {
                        foreach (BaselineRegion r in bl.BaselineRegions)
                        {
                            if (!pair.Value.Contains(r.RegionGUID)) continue;
                            found.Add(r.RegionGUID);
                            string asm = AssemblyNameOf(tr, bl, r.RegionGUID) ?? "—";
                            current.Add(asm);
                            names.Add(MseLoc.F("\"{0}\" ({1})", r.Name, asm));
                        }
                    }
                    stale += pair.Value.Count - found.Count;
                    pair.Value.IntersectWith(found);
                }
                tr.Commit();
            }

            if (stale > 0)
                ed.WriteMessage(MseLoc.F(
                    "\nThe corridor no longer has {0} of the selected regions - the overlay is out of date. Rebuild it with MSE_REFRESHBREAKS.",
                    stale));
            if (names.Count == 0) return;

            ed.WriteMessage(MseLoc.F("\nRegions: {0}.", string.Join(", ", names)));

            // Текущая конструкция предлагается, только если она у всех выбранных одна.
            string currentAssembly = current.Count == 1 ? current.First() : null;
            string what = names.Count == 1
                ? MseLoc.T("the selected region")
                : MseLoc.F("{0} regions", names.Count);
            ObjectId assembly = AskAssembly(doc, what, currentAssembly);
            if (assembly.IsNull) { ed.WriteMessage(MseLoc.T("\nNothing changed.")); return; }

            int changed = 0;
            foreach (var pair in byLink)
                changed += session.Manager.SetRegionsAssembly(pair.Key, pair.Value, assembly);

            if (changed > 0)
                ed.WriteMessage(MseLoc.F("\nAssembly assigned to {0} region(s), the corridor is rebuilt.", changed));
            else
                ed.WriteMessage(MseLoc.T("\nFailed to assign the assembly: region not found."));
        }

        // ------------------------------------------------------------------
        //  ПЕРЕСТРОИТЬ ПРОКСИ ВСЕХ РАЗРЫВОВ
        //
        //  Нужна для чертежей, где прокси уже созданы прежней версией: там
        //  профильная линия могла остаться короткой или вовсе вырожденной.
        //  Модель не трогается — только геометрия линий.
        // ------------------------------------------------------------------
        [CommandMethod("MSE_REFRESHBREAKS")]
        public void RefreshBreaks()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var session = BreakSession.Current;
            if (session == null) { ed.WriteMessage(MseLoc.T("\nNo session.")); return; }

            // Чертежи прежних версий концевых границ не содержат — заводим.
            int terminals = 0;
            foreach (BreakLink l in session.Links.ToList())
                terminals += session.Manager.EnsureTerminals(l);

            int done = 0, failed = 0;

            using (doc.LockDocument())
            using (session.Suspend())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var db = doc.Database;
                BreakOverlay.Unlock(tr, db);

                foreach (var m in session.Store.All)
                {
                    var pv = MseHandles.Open<ProfileView>(tr, db, m.ProfileViewHandle, OpenMode.ForRead);
                    var al = MseHandles.Open<Alignment>(tr, db, m.AlignmentHandle, OpenMode.ForRead);

                    if (pv == null && al == null) { failed++; continue; }

                    try
                    {
                        BreakProxyFactory.UpdateProxyGeometry(tr, m, pv, al);

                        // Прокси из чертежей прежней версии лежат на слое «0»
                        // со штрихпунктиром — переводим их на слой границ.
                        BreakOverlay.AdoptProxy(tr, db, m.ProfileProxyHandle);
                        BreakOverlay.AdoptProxy(tr, db, m.PlanProxyHandle);

                        BreakProxyFactory.BringToFront(
                            tr, db, MseHandles.Resolve(db, m.ProfileProxyHandle));
                        BreakProxyFactory.BringToFront(
                            tr, db, MseHandles.Resolve(db, m.PlanProxyHandle));

                        done++;
                    }
                    catch (System.Exception)
                    {
                        failed++;
                    }
                }

                // Оформление тоже производное — перестраиваем заодно.
                BreakOverlay.RebuildAll(tr, db, session);

                tr.Commit();
            }

            session.SaveLinks();

            ed.WriteMessage(
                MseLoc.F("\nProxies rebuilt: {0}, failed: {1}{2}.", done, failed, (terminals > 0 ? MseLoc.F(", end boundaries added: {0}", terminals) : string.Empty)));
            ed.Regen();
        }

        [CommandMethod("MSE_SAVEBREAKS")]
        public void SaveBreaks() =>
            BreakSession.Current?.Store.SaveToDatabase(AcAp.DocumentManager.MdiActiveDocument.Database);

        // ------------------------------------------------------------------
        //  ДИАГНОСТИКА
        //  Печатает состояние связи, маркеров и фактические границы областей.
        //  Иначе разбирать поведение можно только перезапусками Civil 3D. Не удалять.
        // ------------------------------------------------------------------
        [CommandMethod("MSE_BREAKDIAG")]
        public void Diagnose()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var session = BreakSession.Current;
            if (session == null) { ed.WriteMessage(MseLoc.T("\n[MSE_Break] No session.")); return; }

            var link = session.ActiveLink;
            ed.WriteMessage(MseLoc.T("\n--- MSE_Break ---"));
            ed.WriteMessage(MseLoc.F("\nOperation log (the last line is the step where a crash may have happened): {0}", BreakTrace.Path));

            if (session.Links.Count == 0)
                ed.WriteMessage(MseLoc.T("\nNo links - MSE_LINKPROFILECORRIDOR is required"));

            foreach (BreakLink l in session.Links)
            {
                bool active = ReferenceEquals(l, link);
                ObjectId ctrl = MseHandles.Resolve(doc.Database, l.ControllerHandle);

                ed.WriteMessage(
                    MseLoc.F("\nlink \"{0}\"{1}\n    profile {2}, view {3}, alignment {4}, corridor {5}\n    controller: {6}, color {7}, overlay: {8} obj.\n    edit mode: {9}", l.Label, (active ? MseLoc.T("  [active]") : string.Empty), l.ProfileHandle, l.ProfileViewHandle, l.AlignmentHandle, l.CorridorHandle, (ctrl.IsNull ? MseLoc.T("NONE (MSE_EDITMODE will create it)") : ctrl.Handle.ToString()), BreakController.ColorOf(l), l.OverlayHandles.Count, (session.IsEditMode(l.ProfileHandle) ? MseLoc.T("ON") : MseLoc.T("OFF"))));
            }

            ed.WriteMessage(
                MseLoc.F("\nlayers: boundaries {0}, fills and station labels {1}", (session.AnyEditMode ? MseLoc.T("unlocked") : MseLoc.T("locked")), (session.AnyEditMode ? MseLoc.T("visible") : MseLoc.T("off"))));

            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                // Высота вида двумя мерками: по диапазону отметок и по фактическим
                // габаритам. Расхождение и объясняет, почему вертикаль, построенная
                // по отметкам, выглядит короче самого вида.
                if (link != null)
                {
                    var pv = MseHandles.Open<ProfileView>(
                        tr, doc.Database, link.ProfileViewHandle, OpenMode.ForRead);

                    if (pv != null)
                    {
                        string extents;
                        try
                        {
                            Extents3d e = pv.GeometricExtents;
                            extents = $"{Math.Abs(e.MaxPoint.Y - e.MinPoint.Y):F3}";
                        }
                        catch (System.Exception) { extents = "none"; }

                        ed.WriteMessage(
                            MseLoc.F("\nview: elevations {0:F3}..{1:F3} (range {2:F3}), Y extents {3}\n     elevation range is set {4}, stations {5} {6:F3}..{7:F3}", pv.ElevationMin, pv.ElevationMax, pv.ElevationMax - pv.ElevationMin, extents, (pv.ElevationRangeMode == ElevationRangeType.UserSpecified ? MseLoc.T("manually") : MseLoc.T("automatically")), (pv.StationRangeMode == StationRangeType.UserSpecified ? MseLoc.T("manually") : MseLoc.T("automatically")), pv.StationStart, pv.StationEnd));
                    }

                    // Почему профиль может быть не виден в своём же виде: стиль
                    // не рисует линию, слой погашен, отметки вне показываемого
                    // диапазона, пикеты профиля вне пикетов вида. Все четыре
                    // ответа — здесь, иначе разбирать это можно только вслепую.
                    var prof = MseHandles.Open<Profile>(
                        tr, doc.Database, link.ProfileHandle, OpenMode.ForRead);

                    if (prof == null)
                        ed.WriteMessage(MseLoc.T("\nthe link profile did not open (erased?)"));
                    else
                    {
                        string layerState = "?";
                        try
                        {
                            var lt = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);
                            if (lt.Has(prof.Layer))
                            {
                                var ltr = (LayerTableRecord)tr.GetObject(lt[prof.Layer], OpenMode.ForRead);
                                layerState = ltr.IsOff ? "OFF"
                                           : ltr.IsFrozen ? "FROZEN"
                                           : "visible";
                            }
                        }
                        catch (System.Exception) { }

                        ed.WriteMessage(
                            MseLoc.F("\nprofile \"{0}\": style \"{1}\", layer \"{2}\" ({3}), stations {4:F3}..{5:F3}, elevations {6:F3}..{7:F3}", prof.Name, prof.StyleName, prof.Layer, layerState, prof.StartingStation, prof.EndingStation, prof.ElevationMin, prof.ElevationMax));
                    }
                }

                foreach (var m in session.Store.All.OrderBy(x => x.Station))
                {
                    ed.WriteMessage(
                        MseLoc.F("\nbreak {0:F3}  step={1}  gap={2:F4}  regions {3}/{4}", m.Station, (m.IsStep ? m.StepHeight.ToString("F3") : MseLoc.T("none")), m.Gap, Short(m.LeftRegionId), Short(m.RightRegionId)));

                    // Длины прокси: ноль означает вырожденную линию — её не видно
                    // и не выбрать, хотя объект в чертеже есть.
                    ed.WriteMessage(
                        MseLoc.F("\n    proxy: profile {0}, plan {1}", LineInfo(tr, doc.Database, m.ProfileProxyHandle), LineInfo(tr, doc.Database, m.PlanProxyHandle)));
                }

                // Путь «правка в палитре → перестроение» в чертеже не проверялся.
                // Счётчики показывают, на каком шаге он обрывается: ноль событий —
                // палитра правит набор не через ObjectModified; события есть, а
                // опознанных нет — не сходится цепочка владения от набора к прокси.
                ed.WriteMessage(
                    MseLoc.F("\npalette (break): events {0}, recognized {1}, applied {2}\npalette (mode): recognized {3}, applied {4}", BreakReactor.PropEvents, BreakReactor.PropMatched, BreakReactor.PropApplied, BreakReactor.PropEditMatched, BreakReactor.PropEditApplied));

                // Прямоугольники заливок числами: если полосы выглядят не полосами,
                // отсюда видно, врёт построение штриховки или пересчёт пикета
                // в координаты вида.
                if (link != null)
                    foreach (string line in BreakOverlay.DescribeFills(tr, doc.Database, session, link))
                        ed.WriteMessage(MseLoc.F("\nfill: {0}", line));

                if (link != null)
                {
                    Baseline bl = session.GetBaseline(tr, link);
                    if (bl == null)
                        ed.WriteMessage(MseLoc.T("\nCorridor baseline not found."));
                    else
                        foreach (BaselineRegion r in bl.BaselineRegions)
                            ed.WriteMessage(MseLoc.F("\nregion {0} \"{1}\" {2:F4} .. {3:F4}", Short(r.RegionGUID), r.Name, r.StartStation, r.EndStation));
                }

                ReportOrphanProxies(tr, doc.Database, session, ed);
                tr.Commit();
            }
        }

        /// <summary>
        /// Линии с нашей XData, которые ни одному маркеру не принадлежат.
        /// Это копии прокси: они выглядят как разрывы, но модель о них не знает.
        /// Раньше такая копия работала как настоящая (удаление копии сносило
        /// разрыв), теперь — просто отрезок, и найти их можно только здесь.
        /// </summary>
        private static void ReportOrphanProxies(Transaction tr, Database db,
                                                BreakSession session, Editor ed)
        {
            var btr = (BlockTableRecord)tr.GetObject(
                SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);

            int orphans = 0;
            foreach (ObjectId id in btr)
            {
                if (id.IsErased) continue;

                var ln = tr.GetObject(id, OpenMode.ForRead) as Line;
                if (ln == null) continue;
                if (BreakProxyFactory.GetMarkerGuid(ln) == null) continue;
                if (session.Store.GetByProxy(id.Handle) != null) continue;

                orphans++;
                if (orphans <= 10)
                    ed.WriteMessage(MseLoc.F("\norphan proxy: line {0} (copy?)", id.Handle));
            }

            ed.WriteMessage(orphans == 0 ? MseLoc.T("\nNo foreign proxy lines.") : MseLoc.F("\nTotal orphan proxy lines: {0}. They can simply be erased.", orphans));
        }

        /// <summary>Есть ли прокси и какой он длины — вырожденный виден сразу.</summary>
        private static string LineInfo(Transaction tr, Database db, Handle h)
        {
            var ln = MseHandles.Open<Line>(tr, db, h, OpenMode.ForRead);
            if (ln == null) return "NONE";

            double len = ln.StartPoint.DistanceTo(ln.EndPoint);
            return len < 1e-9
                ? $"{h} DEGENERATE (length 0)"
                : $"{h} length {len:F3}";
        }

        private static string Short(Guid g) =>
            g == Guid.Empty ? "—" : g.ToString("N").Substring(0, 8);

        /// <summary>
        /// Имя конструкции, назначенной области. null — области нет,
        /// конструкции нет или она удалена: всё это для окна выбора одно
        /// и то же — «подсвечивать нечего».
        /// </summary>
        private static string AssemblyNameOf(Transaction tr, Baseline baseline, Guid regionId)
        {
            if (baseline == null || regionId == Guid.Empty) return null;

            try
            {
                foreach (BaselineRegion r in baseline.BaselineRegions)
                {
                    if (r.RegionGUID != regionId) continue;

                    var asm = tr.GetObject(r.AssemblyId, OpenMode.ForRead) as Assembly;
                    return asm?.Name;
                }
            }
            catch (System.Exception) { }

            return null;
        }

        /// <summary>
        /// Спросить конструкцию участка окном со списком. ObjectId.Null означает
        /// «оставить как есть» — в 99 случаях из 100 менять надо одну сторону,
        /// а не обе, и отказ должен быть в одно движение (Отмена или Esc).
        ///
        /// Путь сюда был долгим: сначала «Да/Нет» плюс указание конструкции
        /// мышью в чертеже, потом нумерованный список в командной строке,
        /// теперь окно. Конструкции стоят в стороне от плана отдельной грядкой
        /// и различаются только подписью — щёлкнуть нужную в чертеже трудно,
        /// а набирать номер, сверяясь с напечатанным списком, долго.
        /// </summary>
        /// <param name="currentName">
        /// Имя нынешней конструкции участка — подсвечивается в списке.
        /// null, если нынешней нет или она неизвестна.
        /// </param>
        private static ObjectId AskAssembly(Document doc, string what, string currentName = null)
        {
            return PickAssemblyFromList(
                doc.Editor, doc.Database, CivilApplication.ActiveDocument,
                what, false, currentName);
        }

        /// <summary>
        /// Коридор из списка имеющихся в чертеже. ObjectId.Null — отказ.
        /// </summary>
        private static ObjectId PickCorridorFromList(Editor ed, Database db, CivilDocument civDoc)
        {
            var names = new System.Collections.Generic.List<string>();
            var ids = new System.Collections.Generic.List<ObjectId>();

            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in civDoc.CorridorCollection)
                {
                    var corridor = tr.GetObject(id, OpenMode.ForRead) as Corridor;
                    if (corridor == null) continue;

                    names.Add(corridor.Name);
                    ids.Add(id);
                }
                tr.Commit();
            }

            if (ids.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo corridors in the drawing."));
                return ObjectId.Null;
            }

            return PickFromList(ed, MseLoc.T("Drawing corridors"), MseLoc.T("Corridor number"), names, ids);
        }

        /// <summary>
        /// Конструкция из списка имеющихся в чертеже — ОКНОМ со списком имён,
        /// выбор мышью. ObjectId.Null — отказ.
        ///
        /// <paramref name="optional"/> различает два смысла отказа: при создании
        /// коридора это «строить без конструкции», при правке — «не менять».
        /// Смысл написан в самом окне, чтобы «Отмена» ничем не удивляла.
        /// </summary>
        private static ObjectId PickAssemblyFromList(Editor ed, Database db, CivilDocument civDoc,
                                                     string what, bool optional,
                                                     string currentName = null)
        {
            var names = new System.Collections.Generic.List<string>();
            var ids = new System.Collections.Generic.List<ObjectId>();

            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in civDoc.AssemblyCollection)
                {
                    var asm = tr.GetObject(id, OpenMode.ForRead) as Assembly;
                    if (asm == null) continue;

                    names.Add(asm.Name);
                    ids.Add(id);
                }
                tr.Commit();
            }

            if (ids.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo assemblies in the drawing."));
                return ObjectId.Null;
            }

            // Имена конструкций уникальны в пределах чертежа, поэтому нынешняя
            // находится по имени: держать ещё и её ObjectId ради подсветки
            // значило бы протаскивать его через полкоманды.
            int current = string.IsNullOrEmpty(currentName)
                ? -1
                : names.FindIndex(n => string.Equals(n, currentName, StringComparison.Ordinal));

            int index = PickListDialog.Show(
                MseLoc.T("Corridor assembly"),
                MseLoc.F("Assembly for {0}.{1}", what, (optional ? MseLoc.T("\nCancel - build the corridor without an assembly.") : MseLoc.T("\nCancel - keep the current one."))),
                names, current);

            if (index < 0)
            {
                ed.WriteMessage(optional ? MseLoc.T("\nNo assembly selected - the corridor is built without one.") : MseLoc.T("\nNo assembly selected - the current one is kept."));
                return ObjectId.Null;
            }

                ed.WriteMessage(MseLoc.F("\nAssembly: \"{0}\".", names[index]));
            return ids[index];
        }

        /// <summary>
        /// Нумерованный список в командной строке: печатаем имена, спрашиваем
        /// номер. Ноль — отказ, и он же значение по умолчанию, чтобы Enter
        /// ничего не менял.
        ///
        /// Здесь окна нет намеренно: коридор выбирается ровно один раз, в самом
        /// начале мастера, и всплывающее окно посреди цепочки запросов сбивало
        /// бы ввод. Окно заведено только для конструкций — их перебирают часто
        /// и помногу (см. <see cref="PickListDialog"/>).
        /// </summary>
        private static ObjectId PickFromList(Editor ed, string title, string prompt,
                                             System.Collections.Generic.List<string> names,
                                             System.Collections.Generic.List<ObjectId> ids)
        {
            ed.WriteMessage($"\n{title}:");
            for (int i = 0; i < names.Count; i++)
                ed.WriteMessage($"\n  {i + 1}. {names[i]}");

                var opt = new PromptIntegerOptions(MseLoc.F("\n{0} (0 - cancel)", prompt))
            {
                DefaultValue = 0,
                UseDefaultValue = true,
                LowerLimit = 0,
                UpperLimit = ids.Count,
                AllowNegative = false,
                AllowZero = true
            };

            var res = ed.GetInteger(opt);
            if (res.Status != PromptStatus.OK || res.Value <= 0) return ObjectId.Null;

            return ids[res.Value - 1];
        }

        private static ObjectId Resolve(Database db, Handle h) => MseHandles.Resolve(db, h);

        /// <summary>
        /// Снять защиту с границ на время команды и вернуть её в конце.
        ///
        /// Вне режима редактирования слой границ заблокирован — в этом и смысл
        /// защиты. Но заблокированный объект нельзя и ВЫБРАТЬ, а команды правки
        /// разрыва начинаются именно с выбора прокси: без этого стража они
        /// молча отказывались бы работать всюду, кроме режима редактирования.
        ///
        /// Случайного смещения это не открывает: команду надо ввести осознанно,
        /// а защита возвращается даже при отмене по Esc — за это отвечает
        /// <c>using</c> у вызывающего.
        /// </summary>
        private sealed class BoundaryUnlock : IDisposable
        {
            private readonly Document _doc;
            private readonly BreakSession _session;

            public BoundaryUnlock(Document doc, BreakSession session)
            {
                _doc = doc;
                _session = session;
                Apply(true);
            }

            public void Dispose() => Apply(false);

            private void Apply(bool unlock)
            {
                try
                {
                    using (_doc.LockDocument())
                    using (_session.Suspend())
                    using (var tr = _doc.Database.TransactionManager.StartTransaction())
                    {
                        if (unlock) BreakOverlay.Unlock(tr, _doc.Database);
                        else BreakOverlay.ApplyState(tr, _doc.Database, _session.AnyEditMode);

                        tr.Commit();
                    }
                }
                catch (System.Exception)
                {
                    // Не вышло — команда всё равно должна попробовать отработать.
                }
            }
        }

        /// <summary>
        /// Пикеты, в которых граница вообще возможна: пересечение профиля
        /// и участка коридора, ужатое на <paramref name="margin"/> с каждой стороны.
        ///
        /// У разрыва отступ есть — пара PVI ступени должна поместиться внутрь
        /// профиля, — а у концевой границы он нулевой: ей положено доходить
        /// ровно до края коридора, там ступени нет и упираться не во что.
        /// </summary>
        private static bool TryBreakRange(Transaction tr, Database db, BreakSession session,
                                          IBreakTarget target, double margin,
                                          out double lo, out double hi)
        {
            lo = 0.0;
            hi = 0.0;

            var profile = MseHandles.Open<Profile>(tr, db, target.ProfileHandle, OpenMode.ForRead);
            if (profile == null) return false;

            lo = profile.StartingStation;
            hi = profile.EndingStation;

            Baseline bl = session.GetBaseline(tr, target);
            if (bl != null)
            {
                lo = Math.Max(lo, bl.StartStation);
                hi = Math.Min(hi, bl.EndStation);
            }

            // Смена отметки стоит между двумя профилями: ей можно двигаться
            // вправо до конца профиля ПРАВОЙ части, а не только левой.
            if (target is StationMarker split && split.IsSplit)
                hi = session.SplitEnd(tr, split, hi);

            lo += margin;
            hi -= margin;

            return hi > lo;
        }

        /// <summary>
        /// Профиль базовой линии существующего коридора, построенной по той же
        /// оси, что и выбранный вид профиля.
        ///
        /// Именно он и есть «профиль коридора»: создавать рядом второй, плоский,
        /// незачем — коридор уже стоит на этом. Если подходящих базовых линий
        /// несколько, спрашиваем номер: выбрать не ту значит резать не тот
        /// коридор.
        /// </summary>
        private static bool TryPickBaselineProfile(
            Transaction tr, Editor ed, ObjectId corridorId, ObjectId alignmentId,
            out ObjectId profileId, out string baselineName)
        {
            profileId = ObjectId.Null;
            baselineName = null;

            var corridor = tr.GetObject(corridorId, OpenMode.ForRead) as Corridor;
            if (corridor == null) return false;

            var names = new System.Collections.Generic.List<string>();
            var profiles = new System.Collections.Generic.List<ObjectId>();

            foreach (Baseline bl in corridor.Baselines)
            {
                if (bl.AlignmentId != alignmentId) continue;
                if (bl.ProfileId.IsNull) continue;   // базовая линия по отметкам, без профиля

                names.Add(bl.Name);
                profiles.Add(bl.ProfileId);
            }

            if (profiles.Count == 0) return false;

            int index = 0;

            if (profiles.Count > 1)
            {
                ed.WriteMessage(MseLoc.T("\nCorridor baselines on this alignment:"));
                for (int i = 0; i < names.Count; i++)
                    ed.WriteMessage($"\n  {i + 1}. {names[i]}");

                var opt = new PromptIntegerOptions(MseLoc.T("\nBaseline number"))
                {
                    DefaultValue = 1,
                    UseDefaultValue = true,
                    LowerLimit = 1,
                    UpperLimit = profiles.Count
                };

                var res = ed.GetInteger(opt);
                if (res.Status != PromptStatus.OK) return false;
                index = res.Value - 1;
            }

            profileId = profiles[index];
            baselineName = names[index];
            return true;
        }

        /// <summary>
        /// Набор меток профиля, который ничего не подписывает.
        ///
        /// В шаблонах Civil он обычно называется «_No Labels» / «Нет меток».
        /// Не нашли — отдаём ObjectId.Null: CreateByLayout принимает его как
        /// «без меток». Если и это не пройдёт, вызывающий откатится на первый
        /// набор из списка — метки лучше, чем несозданный профиль.
        /// </summary>
        internal static ObjectId FindEmptyLabelSet(CivilDocument civDoc, Transaction tr)
        {
            try
            {
                foreach (ObjectId id in civDoc.Styles.LabelSetStyles.ProfileLabelSetStyles)
                {
                    var style = tr.GetObject(id, OpenMode.ForRead)
                                as Autodesk.Civil.DatabaseServices.Styles.StyleBase;
                    if (style == null) continue;

                    string name = (style.Name ?? string.Empty).ToLowerInvariant();
                    if (name.Contains("no label") || name.Contains("_no")
                        || name.Contains("нет мет") || name.Contains("без мет"))
                        return id;
                }
            }
            catch (System.Exception)
            {
                // Стилями заведует чертёж, а не мы: не нашли — не беда.
            }

            return ObjectId.Null;
        }
    }
}
