using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Civil3D_commands.Ui
{
    /// <summary>Одна кнопка ленты.</summary>
    public sealed class MseButton
    {
        public string Command;      // имя команды AutoCAD
        public string Title;        // подпись на кнопке (коротко)
        public string Tip;          // подсказка (что делает)
        public MseGlyph Glyph;
        public MseBadge Badge;
        public Color Accent;
        public bool Transparent;    // прозрачная команда: запускается и изнутри чужой команды

        public MseButton(string command, string title, string tip, MseGlyph glyph, MseBadge badge,
                        Color accent, bool transparent = false)
        {
            Command = command; Title = title; Tip = tip;
            Glyph = glyph; Badge = badge; Accent = accent; Transparent = transparent;
        }
    }

    /// <summary>
    /// Колонка панели: либо одна большая кнопка, либо до трёх маленьких друг над другом.
    /// </summary>
    public sealed class MseColumn
    {
        public List<MseButton> Buttons = new List<MseButton>();
        public bool Large => Buttons.Count == 1 && LargeFlag;
        public bool LargeFlag;

        public static MseColumn Big(MseButton b)
        {
            var c = new MseColumn { LargeFlag = true };
            c.Buttons.Add(b);
            return c;
        }

        public static MseColumn Small(params MseButton[] buttons)
        {
            var c = new MseColumn();
            c.Buttons.AddRange(buttons.Take(3));
            return c;
        }
    }

    public sealed class MsePanelDef
    {
        public string Id;
        public string Title;
        public List<MseColumn> Columns = new List<MseColumn>();
    }

    /// <summary>
    /// Каталог команд плагина: единый источник для ленты, значков и документации.
    /// Имена команд — как в <c>[CommandMethod]</c>; менять их здесь и в коде вместе.
    /// </summary>
    public static class MseCatalog
    {
        public static List<MsePanelDef> Panels()
        {
            var panels = new List<MsePanelDef>();

            // ---------------- Облицовка ----------------
            var facing = new MsePanelDef { Id = "MSE_PANEL_FACING", Title = "Облицовка" };
            facing.Columns.Add(MseColumn.Big(new MseButton("MSE_FacingCreate", "Создать",
                "Создать параметрическую облицовку стены по линии в плане.",
                MseGlyph.Wall, MseBadge.Plus, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Big(new MseButton("MSE_FacingByProfile", "По профилю",
                "Пересчитать облицовку по профилю: стена растёт и обрезается вместе с ним.",
                MseGlyph.Profile, MseBadge.Project, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Small(
                new MseButton("MSE_FacingEdit", "Правка", "Изменить параметры облицовки: блок, ряды, отметку низа.",
                    MseGlyph.Wall, MseBadge.Edit, MseIcons.Facing),
                new MseButton("MSE_FacingRebuild", "Перестроить", "Перестроить выбранную облицовку.",
                    MseGlyph.Wall, MseBadge.Refresh, MseIcons.Facing),
                new MseButton("MSE_FacingDelete", "Удалить", "Удалить облицовку вместе с контроллером.",
                    MseGlyph.Wall, MseBadge.Delete, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Small(
                new MseButton("MSE_FacingRebuildAll", "Перестроить всё", "Перестроить всю облицовку чертежа.",
                    MseGlyph.Layers, MseBadge.Refresh, MseIcons.Facing),
                new MseButton("MSE_FacingRotate", "Повернуть", "Повернуть раскладку блоков облицовки.",
                    MseGlyph.Wall, MseBadge.Rotate, MseIcons.Facing),
                new MseButton("MSE_FacingMode", "Режим", "Переключить режим отображения облицовки.",
                    MseGlyph.Wall, MseBadge.Gear, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Small(
                new MseButton("MSE_FacingGap", "Разрывы", "Разрывы в ряду облицовки.",
                    MseGlyph.Break, MseBadge.Edit, MseIcons.Facing),
                new MseButton("MSE_FacingReplace", "Заменить блок", "Заменить блок облицовки на другой.",
                    MseGlyph.Wall, MseBadge.Swap, MseIcons.Facing),
                new MseButton("MSE_FacingProject", "Проекции", "Восстановить проекции облицовки на видах.",
                    MseGlyph.Wall, MseBadge.Project, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Big(new MseButton("MSE_FacingTable", "Таблички",
                "Таблички слева от вида профиля.",
                MseGlyph.Table, MseBadge.Plus, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Small(
                new MseButton("MSE_FacingDiag", "Диагностика", "Счётчики оверрула облицовки.",
                    MseGlyph.Wall, MseBadge.Info, MseIcons.Service),
                new MseButton("MSE_FacingAngle", "Угол", "Диагностика поворота облицовки.",
                    MseGlyph.Wall, MseBadge.Info, MseIcons.Service)));
            panels.Add(facing);

            // ---------------- Редактирование коридора ----------------
            var breaks = new MsePanelDef { Id = "MSE_PANEL_BREAKS", Title = "Редактирование коридора" };
            breaks.Columns.Add(MseColumn.Big(new MseButton("MSE_LINKPROFILECORRIDOR", "Связать",
                "Связать вид профиля с коридором (мастер).",
                MseGlyph.Link, MseBadge.Plus, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Big(new MseButton("MSE_EDITMODE", "Редактор связи",
                "Единый вход в правку: связь, разрыв, перенос, конструкции, смена отметки.",
                MseGlyph.Marker, MseBadge.Edit, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Big(new MseButton("MSE_BOTTOMSTEP", "Смена отметки",
                "Разделить профиль и коридор на две части с вертикальным скачком отметки.",
                MseGlyph.Level, MseBadge.Plus, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Small(
                new MseButton("MSE_CREATEBREAK", "Разрыв", "Создать разрыв коридора (со ступенью или без).",
                    MseGlyph.Break, MseBadge.Plus, MseIcons.Breaks),
                new MseButton("MSE_DELETEBREAK", "Удалить разрыв", "Удалить разрыв по его прокси.",
                    MseGlyph.Break, MseBadge.Delete, MseIcons.Breaks),
                new MseButton("MSE_REFRESHBREAKS", "Обновить", "Перестроить прокси и оформление разрывов.",
                    MseGlyph.Marker, MseBadge.Refresh, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Small(
                new MseButton("MSE_SAVEBREAKS", "Сохранить", "Записать модель разрывов в чертёж.",
                    MseGlyph.Marker, MseBadge.Save, MseIcons.Breaks),
                new MseButton("MSE_BREAKDIAG", "Диагностика", "Диагностика связи, маркеров и областей коридора.",
                    MseGlyph.Marker, MseBadge.Info, MseIcons.Service)));
            panels.Add(breaks);

            // ---------------- Сечения коридора на профиле ----------------
            var sections = new MsePanelDef { Id = "MSE_PANEL_SECTIONS", Title = "Сечения коридора на профиле" };
            sections.Columns.Add(MseColumn.Big(new MseButton("MSE_SECTIONMARKS", "Вынести сечения",
                "Вынести отметки разрезов на профиль по линиям выборки.",
                MseGlyph.Section, MseBadge.Plus, MseIcons.Sections)));
            sections.Columns.Add(MseColumn.Big(new MseButton("MSE_SECTIONMARKEDIT", "Править отметки",
                "Блок, разворот, удаление и обновление отметок разрезов.",
                MseGlyph.Section, MseBadge.Edit, MseIcons.Sections)));
            sections.Columns.Add(MseColumn.Small(
                new MseButton("MSE_SECTIONMARKDIAG", "Диагностика", "Диагностика отметок разрезов.",
                    MseGlyph.Section, MseBadge.Info, MseIcons.Service)));
            sections.Columns.Add(MseColumn.Big(new MseButton("MSE_SECTIONEDITOR", "Редактор сечений",
                "Окно конструктора сечений стены: заготовки, узлы, предпросмотр, создание пакета для Civil 3D.",
                MseGlyph.Section, MseBadge.Gear, MseIcons.Sections)));
            panels.Add(sections);

            // ---------------- Коридор ----------------
            // На ленте оставлена одна команда; прочие (поверхности, переименование подсборок,
            // нарезка, ступени, очистка экспорта) в коде есть, но с ленты убраны как неактуальные.
            var corridor = new MsePanelDef { Id = "MSE_PANEL_CORRIDOR", Title = "Коридор" };
            corridor.Columns.Add(MseColumn.Big(new MseButton("MSE_ExtractCorridorPolylines", "Полилинии",
                "Полилинии из коридора по группировке Z.",
                MseGlyph.Corridor, MseBadge.Project, MseIcons.Corridor)));
            panels.Add(corridor);

            // ---------------- Ведомости и свойства ----------------
            var reports = new MsePanelDef { Id = "MSE_PANEL_REPORTS", Title = "Ведомости и свойства" };
            reports.Columns.Add(MseColumn.Big(new MseButton("MSE_MATERIALS", "Ведомость",
                "Ведомость материалов стены с таблицей.",
                MseGlyph.List, MseBadge.Plus, MseIcons.Reports)));
            reports.Columns.Add(MseColumn.Small(
                new MseButton("MSE_AddGeoPropsToPropertySet", "Геосвойства", "Добавить геосвойства в набор характеристик.",
                    MseGlyph.Table, MseBadge.Gear, MseIcons.Reports)));
            panels.Add(reports);

            // ---------------- Общее ----------------
            var general = new MsePanelDef { Id = "MSE_PANEL_GENERAL", Title = "Общее" };
            general.Columns.Add(MseColumn.Big(new MseButton("PTP", "Точка по профилю",
                "Прозрачная команда: изнутри любой команды, в ответ на запрос точки, щёлкните пикет и отметку " +
                "на виде профиля — точка встанет в плане. Нажимается и во время другой команды.",
                MseGlyph.Crosshair, MseBadge.None, MseIcons.General, transparent: true)));
            general.Columns.Add(MseColumn.Small(
                new MseButton("PTPOFF", "Выключить", "Выключить режим «Точка по профилю».",
                    MseGlyph.Crosshair, MseBadge.Delete, MseIcons.General, transparent: true),
                new MseButton("PTPDIAG", "Диагностика", "Диагностика прозрачной команды.",
                    MseGlyph.Crosshair, MseBadge.Info, MseIcons.Service)));
            panels.Add(general);

            return panels;
        }
    }

    /// <summary>
    /// Собственная вкладка ленты «MSE Стена». Создаётся при загрузке плагина; если ленты
    /// ещё нет (плагин грузится вместе с запуском программы), ждёт её появления.
    /// Если вкладка пропала (смена рабочего пространства) — команда <c>MSE_RIBBON</c>
    /// создаёт её заново.
    /// </summary>
    public static class MseRibbon
    {
        public const string TabId = "MSE_TAB_MAIN";
        public const string TabTitle = "MSE Стена";

        private static bool _hooked;
        private static bool _building;
        private static int _idleLeft;
        private static readonly MseCommandHandler Handler = new MseCommandHandler();

        // Счётчики для MSE_RIBBON: по ним видно, возвращалась ли вкладка сама.
        public static int Restored;
        public static string LastError;

        /// <summary>
        /// Создать вкладку и следить за ней. Смена рабочего пространства («Рисование
        /// и аннотации» и обратно) заставляет AutoCAD пересобрать ленту из своих
        /// настроек, и вкладка, созданная кодом, пропадает. Поэтому одного создания
        /// при загрузке мало: вкладка возвращается по трём поводам — инициализация
        /// элементов ленты, смена WSCURRENT (с повторами в Idle, потому что лента
        /// пересобирается уже ПОСЛЕ события) и активация документа.
        /// </summary>
        public static void Create()
        {
            Hook();
            EnsureTab();
        }

        private static void Hook()
        {
            if (_hooked) return;
            _hooked = true;

            ComponentManager.ItemInitialized += (s, e) => EnsureTab();
            AcAp.SystemVariableChanged += OnSystemVariableChanged;
            AcAp.DocumentManager.DocumentActivated += (s, e) => EnsureTab();
        }

        private static void OnSystemVariableChanged(object sender, SystemVariableChangedEventArgs e)
        {
            if (!string.Equals(e.Name, "WSCURRENT", StringComparison.OrdinalIgnoreCase)) return;

            // Лента пересобирается после события, а не во время: проверяем несколько раз.
            if (_idleLeft == 0) AcAp.Idle += OnIdle;
            _idleLeft = 60;
        }

        private static void OnIdle(object sender, EventArgs e)
        {
            if (EnsureTab() || --_idleLeft <= 0)
            {
                _idleLeft = 0;
                AcAp.Idle -= OnIdle;
            }
        }

        /// <summary>
        /// Вкладка есть на ленте? Нет — построить. false — ленты ещё нет или вкладки
        /// пока нет (повторим на следующем поводе).
        /// </summary>
        private static bool EnsureTab()
        {
            if (_building) return false;

            RibbonControl ribbon = ComponentManager.Ribbon;
            if (ribbon == null) return false;

            if (ribbon.Tabs.Any(t => t.Id == TabId)) return true;

            _building = true;
            try
            {
                Build(ribbon);
                Restored++;
                return true;
            }
            catch (System.Exception ex)
            {
                // лента — удобство, а не механика
                LastError = ex.Message;
                return false;
            }
            finally
            {
                _building = false;
            }
        }

        /// <summary>Открыть вкладку (если она есть).</summary>
        public static void Activate()
        {
            RibbonControl ribbon = ComponentManager.Ribbon;
            RibbonTab tab = ribbon?.Tabs.FirstOrDefault(t => t.Id == TabId);
            if (tab != null) tab.IsActive = true;
        }

        /// <summary>Построить вкладку. Идемпотентно: прежняя вкладка с тем же Id убирается.</summary>
        public static void Build(RibbonControl ribbon)
        {
            RibbonTab old = ribbon.Tabs.FirstOrDefault(t => t.Id == TabId);
            if (old != null) ribbon.Tabs.Remove(old);

            var tab = new RibbonTab { Id = TabId, Title = TabTitle, Name = TabTitle };

            foreach (MsePanelDef def in MseCatalog.Panels())
                tab.Panels.Add(BuildPanel(def));

            ribbon.Tabs.Add(tab);
        }

        private static RibbonPanel BuildPanel(MsePanelDef def)
        {
            var source = new RibbonPanelSource { Id = def.Id + "_SRC", Title = def.Title, Name = def.Title };
            var panel = new RibbonPanel { Source = source, Id = def.Id };

            foreach (MseColumn col in def.Columns)
            {
                if (col.Large)
                {
                    source.Items.Add(MakeButton(col.Buttons[0], large: true));
                }
                else
                {
                    // Несколько маленьких кнопок друг над другом: строки разделяет RibbonRowBreak.
                    var rows = new RibbonRowPanel();
                    for (int i = 0; i < col.Buttons.Count; i++)
                    {
                        if (i > 0) rows.Items.Add(new RibbonRowBreak());
                        rows.Items.Add(MakeButton(col.Buttons[i], large: false));
                    }
                    source.Items.Add(rows);
                }
            }

            return panel;
        }

        private static RibbonButton MakeButton(MseButton def, bool large)
        {
            var button = new RibbonButton
            {
                Id = "MSE_BTN_" + def.Command,
                Text = def.Title,
                Name = def.Title,
                ShowText = true,
                ShowImage = true,
                Size = large ? RibbonItemSize.Large : RibbonItemSize.Standard,
                Orientation = large ? Orientation.Vertical : Orientation.Horizontal,
                Image = Source(def, 16),
                LargeImage = Source(def, 32),
                CommandHandler = Handler,
                // Без пробела на конце: перевод строки добавляет обработчик, а пробел
                // перед ним был бы вторым Enter — он принял бы значение по умолчанию
                // на первом же запросе команды.
                CommandParameter = def.Transparent ? "'" + def.Command : def.Command,
                ToolTip = new RibbonToolTip
                {
                    Title = def.Title,
                    Content = def.Tip,
                    Command = def.Command
                }
            };

            return button;
        }

        // Значок — PNG из памяти. BitmapImage с OnLoad не держит поток открытым.
        private static System.Windows.Media.ImageSource Source(MseButton def, int size)
        {
            byte[] png = MseIcons.ToPng(def.Glyph, def.Badge, def.Accent, size);

            using (var ms = new MemoryStream(png))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = ms;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }
    }

    /// <summary>
    /// Запускает команду из <c>CommandParameter</c> кнопки. Обычная команда предваряется
    /// двумя Esc — как у штатных кнопок ленты: недоделанный ввод прежней команды сбрасывается.
    /// Прозрачная (начинается с апострофа) идёт как есть: её смысл — работать поверх чужой.
    /// </summary>
    public sealed class MseCommandHandler : ICommand
    {
        public event EventHandler CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object parameter) => true;

        public void Execute(object parameter)
        {
            try
            {
                var item = parameter as RibbonCommandItem;
                string text = item?.CommandParameter as string;
                if (string.IsNullOrEmpty(text)) return;

                Document doc = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;

                bool transparent = text.StartsWith("'", StringComparison.Ordinal);
                string macro = (transparent ? string.Empty : "\u0003\u0003") + text;

                // Без перевода строки на конце строка только набирается и не выполняется.
                if (!macro.EndsWith("\n", StringComparison.Ordinal)) macro += "\n";

                doc.SendStringToExecute(macro, true, false, true);
            }
            catch (System.Exception)
            {
                // нажатие кнопки не должно ронять программу
            }
        }
    }
}
