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

namespace Civil3D_commands.Ui
{
    /// <summary>Одна кнопка ленты.</summary>
    public sealed class RwButton
    {
        public string Command;      // имя команды AutoCAD
        public string Title;        // подпись на кнопке (коротко)
        public string Tip;          // подсказка (что делает)
        public RwGlyph Glyph;
        public RwBadge Badge;
        public Color Accent;
        public bool Transparent;    // прозрачная команда: запускается и изнутри чужой команды

        public RwButton(string command, string title, string tip, RwGlyph glyph, RwBadge badge,
                        Color accent, bool transparent = false)
        {
            Command = command; Title = title; Tip = tip;
            Glyph = glyph; Badge = badge; Accent = accent; Transparent = transparent;
        }
    }

    /// <summary>
    /// Колонка панели: либо одна большая кнопка, либо до трёх маленьких друг над другом.
    /// </summary>
    public sealed class RwColumn
    {
        public List<RwButton> Buttons = new List<RwButton>();
        public bool Large => Buttons.Count == 1 && LargeFlag;
        public bool LargeFlag;

        public static RwColumn Big(RwButton b)
        {
            var c = new RwColumn { LargeFlag = true };
            c.Buttons.Add(b);
            return c;
        }

        public static RwColumn Small(params RwButton[] buttons)
        {
            var c = new RwColumn();
            c.Buttons.AddRange(buttons.Take(3));
            return c;
        }
    }

    public sealed class RwPanelDef
    {
        public string Id;
        public string Title;
        public List<RwColumn> Columns = new List<RwColumn>();
    }

    /// <summary>
    /// Каталог команд плагина: единый источник для ленты, значков и документации.
    /// Имена команд — как в <c>[CommandMethod]</c>; менять их здесь и в коде вместе.
    /// </summary>
    public static class RwCatalog
    {
        public static List<RwPanelDef> Panels()
        {
            var panels = new List<RwPanelDef>();

            // ---------------- Облицовка ----------------
            var facing = new RwPanelDef { Id = "RW_PANEL_FACING", Title = "Облицовка" };
            facing.Columns.Add(RwColumn.Big(new RwButton("RW_FacingCreate", "Создать",
                "Создать параметрическую облицовку стены по линии в плане.",
                RwGlyph.Wall, RwBadge.Plus, RwIcons.Facing)));
            facing.Columns.Add(RwColumn.Big(new RwButton("RW_FacingByProfile", "По профилю",
                "Пересчитать облицовку по профилю: стена растёт и обрезается вместе с ним.",
                RwGlyph.Profile, RwBadge.Project, RwIcons.Facing)));
            facing.Columns.Add(RwColumn.Small(
                new RwButton("RW_FacingEdit", "Правка", "Изменить параметры облицовки: блок, ряды, отметку низа.",
                    RwGlyph.Wall, RwBadge.Edit, RwIcons.Facing),
                new RwButton("RW_FacingRebuild", "Перестроить", "Перестроить выбранную облицовку.",
                    RwGlyph.Wall, RwBadge.Refresh, RwIcons.Facing),
                new RwButton("RW_FacingDelete", "Удалить", "Удалить облицовку вместе с контроллером.",
                    RwGlyph.Wall, RwBadge.Delete, RwIcons.Facing)));
            facing.Columns.Add(RwColumn.Small(
                new RwButton("RW_FacingRebuildAll", "Перестроить всё", "Перестроить всю облицовку чертежа.",
                    RwGlyph.Layers, RwBadge.Refresh, RwIcons.Facing),
                new RwButton("RW_FacingRotate", "Повернуть", "Повернуть раскладку блоков облицовки.",
                    RwGlyph.Wall, RwBadge.Rotate, RwIcons.Facing),
                new RwButton("RW_FacingMode", "Режим", "Переключить режим отображения облицовки.",
                    RwGlyph.Wall, RwBadge.Gear, RwIcons.Facing)));
            facing.Columns.Add(RwColumn.Small(
                new RwButton("RW_FacingGap", "Разрывы", "Разрывы в ряду облицовки.",
                    RwGlyph.Break, RwBadge.Edit, RwIcons.Facing),
                new RwButton("RW_FacingReplace", "Заменить блок", "Заменить блок облицовки на другой.",
                    RwGlyph.Wall, RwBadge.Swap, RwIcons.Facing),
                new RwButton("RW_FacingProject", "Проекции", "Восстановить проекции облицовки на видах.",
                    RwGlyph.Wall, RwBadge.Project, RwIcons.Facing)));
            facing.Columns.Add(RwColumn.Big(new RwButton("RW_FacingTable", "Таблички",
                "Таблички слева от вида профиля.",
                RwGlyph.Table, RwBadge.Plus, RwIcons.Facing)));
            panels.Add(facing);

            // ---------------- Разрывы коридора ----------------
            var breaks = new RwPanelDef { Id = "RW_PANEL_BREAKS", Title = "Разрывы коридора" };
            breaks.Columns.Add(RwColumn.Big(new RwButton("RW_LINKPROFILECORRIDOR", "Связать",
                "Связать вид профиля с коридором (мастер).",
                RwGlyph.Link, RwBadge.Plus, RwIcons.Breaks)));
            breaks.Columns.Add(RwColumn.Big(new RwButton("RW_EDITMODE", "Редактор связи",
                "Единый вход в правку: связь, разрыв, перенос, конструкции, смена отметки.",
                RwGlyph.Marker, RwBadge.Edit, RwIcons.Breaks)));
            breaks.Columns.Add(RwColumn.Big(new RwButton("RW_BOTTOMSTEP", "Смена отметки",
                "Разделить профиль и коридор на две части с вертикальным скачком отметки.",
                RwGlyph.Level, RwBadge.Plus, RwIcons.Breaks)));
            breaks.Columns.Add(RwColumn.Small(
                new RwButton("RW_CREATEBREAK", "Разрыв", "Создать разрыв коридора (со ступенью или без).",
                    RwGlyph.Break, RwBadge.Plus, RwIcons.Breaks),
                new RwButton("RW_DELETEBREAK", "Удалить разрыв", "Удалить разрыв по его прокси.",
                    RwGlyph.Break, RwBadge.Delete, RwIcons.Breaks),
                new RwButton("RW_REFRESHBREAKS", "Обновить", "Перестроить прокси и оформление разрывов.",
                    RwGlyph.Marker, RwBadge.Refresh, RwIcons.Breaks)));
            breaks.Columns.Add(RwColumn.Small(
                new RwButton("RW_SAVEBREAKS", "Сохранить", "Записать модель разрывов в чертёж.",
                    RwGlyph.Marker, RwBadge.Save, RwIcons.Breaks)));
            panels.Add(breaks);

            // ---------------- Отметки разрезов ----------------
            var sections = new RwPanelDef { Id = "RW_PANEL_SECTIONS", Title = "Отметки разрезов" };
            sections.Columns.Add(RwColumn.Big(new RwButton("RW_SECTIONMARKS", "Вынести сечения",
                "Вынести отметки разрезов на профиль по линиям выборки.",
                RwGlyph.Section, RwBadge.Plus, RwIcons.Sections)));
            sections.Columns.Add(RwColumn.Big(new RwButton("RW_SECTIONMARKEDIT", "Править отметки",
                "Блок, разворот, удаление и обновление отметок разрезов.",
                RwGlyph.Section, RwBadge.Edit, RwIcons.Sections)));
            panels.Add(sections);

            // ---------------- Коридор ----------------
            var corridor = new RwPanelDef { Id = "RW_PANEL_CORRIDOR", Title = "Коридор" };
            corridor.Columns.Add(RwColumn.Big(new RwButton("RW_CREATESURFACES", "Поверхности",
                "Создать поверхности коридора.",
                RwGlyph.Surface, RwBadge.Plus, RwIcons.Corridor)));
            corridor.Columns.Add(RwColumn.Small(
                new RwButton("RW_RENAMESUBS", "Переименовать", "Переименовать подсборки и области коридора.",
                    RwGlyph.Corridor, RwBadge.Edit, RwIcons.Corridor),
                new RwButton("RW_SPLITCORRBYPROF", "Нарезка по профилю", "Нарезать коридор по профилю.",
                    RwGlyph.Corridor, RwBadge.Arrows, RwIcons.Corridor),
                new RwButton("RW_ADDSTEPS", "Ступени", "Добавить ступени в профиль коридора.",
                    RwGlyph.Step, RwBadge.Plus, RwIcons.Corridor)));
            corridor.Columns.Add(RwColumn.Small(
                new RwButton("RW_DELETESURF", "Удалить поверхности", "Удалить поверхности коридора.",
                    RwGlyph.Surface, RwBadge.Delete, RwIcons.Corridor),
                new RwButton("RW_ExtractCorridorPolylines", "Полилинии", "Полилинии из коридора по группировке Z.",
                    RwGlyph.Corridor, RwBadge.Project, RwIcons.Corridor),
                new RwButton("RW_CLEANEXPORT", "Очистка экспорта", "Удалить слои после экспорта коридора в DWG.",
                    RwGlyph.Layers, RwBadge.Delete, RwIcons.Corridor)));
            panels.Add(corridor);

            // ---------------- Ведомости и свойства ----------------
            var reports = new RwPanelDef { Id = "RW_PANEL_REPORTS", Title = "Ведомости и свойства" };
            reports.Columns.Add(RwColumn.Big(new RwButton("RW_MATERIALS", "Ведомость",
                "Ведомость материалов стены с таблицей.",
                RwGlyph.List, RwBadge.Plus, RwIcons.Reports)));
            reports.Columns.Add(RwColumn.Small(
                new RwButton("RW_WallPolylines", "Полилинии стены", "Полилинии стены для ведомости.",
                    RwGlyph.Area, RwBadge.Project, RwIcons.Reports),
                new RwButton("RW_AddGeoPropsToPropertySet", "Геосвойства", "Добавить геосвойства в набор характеристик.",
                    RwGlyph.Table, RwBadge.Gear, RwIcons.Reports)));
            panels.Add(reports);

            // ---------------- Общее ----------------
            var general = new RwPanelDef { Id = "RW_PANEL_GENERAL", Title = "Общее" };
            general.Columns.Add(RwColumn.Big(new RwButton("PTP", "Точка по профилю",
                "Прозрачная команда: изнутри любой команды, в ответ на запрос точки, щёлкните пикет и отметку " +
                "на виде профиля — точка встанет в плане. Нажимается и во время другой команды.",
                RwGlyph.Crosshair, RwBadge.None, RwIcons.General, transparent: true)));
            general.Columns.Add(RwColumn.Small(
                new RwButton("PTPOFF", "Выключить", "Выключить режим «Точка по профилю».",
                    RwGlyph.Crosshair, RwBadge.Delete, RwIcons.General, transparent: true)));
            panels.Add(general);

            // ---------------- Диагностика ----------------
            var service = new RwPanelDef { Id = "RW_PANEL_SERVICE", Title = "Диагностика" };
            service.Columns.Add(RwColumn.Small(
                new RwButton("RW_BREAKDIAG", "Разрывы", "Диагностика связи, маркеров и областей коридора.",
                    RwGlyph.Marker, RwBadge.Info, RwIcons.Service),
                new RwButton("RW_FacingDiag", "Облицовка", "Счётчики оверрула облицовки.",
                    RwGlyph.Wall, RwBadge.Info, RwIcons.Service),
                new RwButton("RW_FacingAngle", "Угол облицовки", "Диагностика поворота облицовки.",
                    RwGlyph.Wall, RwBadge.Info, RwIcons.Service)));
            service.Columns.Add(RwColumn.Small(
                new RwButton("RW_SECTIONMARKDIAG", "Отметки", "Диагностика отметок разрезов.",
                    RwGlyph.Section, RwBadge.Info, RwIcons.Service),
                new RwButton("PTPDIAG", "Точка по профилю", "Диагностика прозрачной команды.",
                    RwGlyph.Crosshair, RwBadge.Info, RwIcons.Service)));
            panels.Add(service);

            return panels;
        }
    }

    /// <summary>
    /// Собственная вкладка ленты «RW Стена». Создаётся при загрузке плагина; если ленты
    /// ещё нет (плагин грузится вместе с запуском программы), ждёт её появления.
    /// Если вкладка пропала (смена рабочего пространства) — команда <c>RW_RIBBON</c>
    /// создаёт её заново.
    /// </summary>
    public static class RwRibbon
    {
        public const string TabId = "RW_TAB_MAIN";
        public const string TabTitle = "RW Стена";

        private static bool _waiting;
        private static readonly RwCommandHandler Handler = new RwCommandHandler();

        public static void Create()
        {
            RibbonControl ribbon = ComponentManager.Ribbon;
            if (ribbon != null)
            {
                Build(ribbon);
                return;
            }

            if (_waiting) return;
            _waiting = true;
            ComponentManager.ItemInitialized += OnItemInitialized;
        }

        /// <summary>Открыть вкладку (если она есть).</summary>
        public static void Activate()
        {
            RibbonControl ribbon = ComponentManager.Ribbon;
            RibbonTab tab = ribbon?.Tabs.FirstOrDefault(t => t.Id == TabId);
            if (tab != null) tab.IsActive = true;
        }

        private static void OnItemInitialized(object sender, RibbonItemEventArgs e)
        {
            RibbonControl ribbon = ComponentManager.Ribbon;
            if (ribbon == null) return;

            ComponentManager.ItemInitialized -= OnItemInitialized;
            _waiting = false;

            try { Build(ribbon); }
            catch (System.Exception) { /* лента — удобство, а не механика */ }
        }

        /// <summary>Построить вкладку. Идемпотентно: прежняя вкладка с тем же Id убирается.</summary>
        public static void Build(RibbonControl ribbon)
        {
            RibbonTab old = ribbon.Tabs.FirstOrDefault(t => t.Id == TabId);
            if (old != null) ribbon.Tabs.Remove(old);

            var tab = new RibbonTab { Id = TabId, Title = TabTitle, Name = TabTitle };

            foreach (RwPanelDef def in RwCatalog.Panels())
                tab.Panels.Add(BuildPanel(def));

            ribbon.Tabs.Add(tab);
        }

        private static RibbonPanel BuildPanel(RwPanelDef def)
        {
            var source = new RibbonPanelSource { Id = def.Id + "_SRC", Title = def.Title, Name = def.Title };
            var panel = new RibbonPanel { Source = source, Id = def.Id };

            foreach (RwColumn col in def.Columns)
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

        private static RibbonButton MakeButton(RwButton def, bool large)
        {
            var button = new RibbonButton
            {
                Id = "RW_BTN_" + def.Command,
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
        private static System.Windows.Media.ImageSource Source(RwButton def, int size)
        {
            byte[] png = RwIcons.ToPng(def.Glyph, def.Badge, def.Accent, size);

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
    public sealed class RwCommandHandler : ICommand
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
