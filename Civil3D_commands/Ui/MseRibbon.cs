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
            var facing = new MsePanelDef { Id = "MSE_PANEL_FACING", Title = MseLoc.T("Facing") };
            facing.Columns.Add(MseColumn.Big(new MseButton("MSE_FacingCreate", MseLoc.T("Create"),
                MseLoc.T("Create a parametric wall facing from a line in plan."),
                MseGlyph.Wall, MseBadge.Plus, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Big(new MseButton("MSE_FacingByProfile", MseLoc.T("By profile"),
                MseLoc.T("Recalculate the facing from the profile: the wall grows and is trimmed with it."),
                MseGlyph.Profile, MseBadge.Project, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Small(
                new MseButton("MSE_FacingEdit", MseLoc.T("Edit"), MseLoc.T("Change facing parameters: block, rows, bottom elevation."),
                    MseGlyph.Wall, MseBadge.Edit, MseIcons.Facing),
                new MseButton("MSE_FacingRebuild", MseLoc.T("Rebuild"), MseLoc.T("Rebuild the selected facing."),
                    MseGlyph.Wall, MseBadge.Refresh, MseIcons.Facing),
                new MseButton("MSE_FacingDelete", MseLoc.T("Delete"), MseLoc.T("Delete the facing together with its controller."),
                    MseGlyph.Wall, MseBadge.Delete, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Small(
                new MseButton("MSE_FacingRebuildAll", MseLoc.T("Rebuild all"), MseLoc.T("Rebuild all facings in the drawing."),
                    MseGlyph.Layers, MseBadge.Refresh, MseIcons.Facing),
                new MseButton("MSE_FacingRotate", MseLoc.T("Rotate"), MseLoc.T("Rotate the facing block layout."),
                    MseGlyph.Wall, MseBadge.Rotate, MseIcons.Facing),
                new MseButton("MSE_FacingMode", MseLoc.T("Mode"), MseLoc.T("Switch the facing display mode."),
                    MseGlyph.Wall, MseBadge.Gear, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Small(
                new MseButton("MSE_FacingGap", MseLoc.T("Gaps"), MseLoc.T("Gaps in a facing row."),
                    MseGlyph.Break, MseBadge.Edit, MseIcons.Facing),
                new MseButton("MSE_FacingReplace", MseLoc.T("Replace block"), MseLoc.T("Replace the facing block with another one."),
                    MseGlyph.Wall, MseBadge.Swap, MseIcons.Facing),
                new MseButton("MSE_FacingProject", MseLoc.T("Projections"), MseLoc.T("Restore facing projections on views."),
                    MseGlyph.Wall, MseBadge.Project, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Big(new MseButton("MSE_FacingTable", MseLoc.T("Tables"),
                MseLoc.T("Tables to the left of the profile view."),
                MseGlyph.Table, MseBadge.Plus, MseIcons.Facing)));
            facing.Columns.Add(MseColumn.Big(new MseButton("MSE_FacingExport3d", MseLoc.T("Export 3D"),
                MseLoc.T("Extract chosen views of the facing multi-view blocks into another drawing."),
                MseGlyph.Wall, MseBadge.Arrows, MseIcons.Facing)));
            // Диагностические команды (MSE_FacingDiag, MSE_FacingAngle, MSE_BREAKDIAG, MSE_SECTIONMARKDIAG,
            // PTPDIAG) на ленте нет: они работают из командной строки.
            panels.Add(facing);

            // ---------------- Редактирование коридора ----------------
            var breaks = new MsePanelDef { Id = "MSE_PANEL_BREAKS", Title = MseLoc.T("Corridor editing") };
            breaks.Columns.Add(MseColumn.Big(new MseButton("MSE_LINKPROFILECORRIDOR", MseLoc.T("Link"),
                MseLoc.T("Link a profile view to a corridor (wizard)."),
                MseGlyph.Link, MseBadge.Plus, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Big(new MseButton("MSE_EDITMODE", MseLoc.T("Link editor"),
                MseLoc.T("Single entry point for editing: link, break, move, assemblies, elevation change."),
                MseGlyph.Marker, MseBadge.Edit, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Big(new MseButton("MSE_BOTTOMSTEP", MseLoc.T("Elevation change"),
                MseLoc.T("Split the profile and corridor into two parts with a vertical elevation step."),
                MseGlyph.Level, MseBadge.Plus, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Small(
                new MseButton("MSE_CREATEBREAK", MseLoc.T("Break"), MseLoc.T("Create a corridor break (with or without a step)."),
                    MseGlyph.Break, MseBadge.Plus, MseIcons.Breaks),
                new MseButton("MSE_DELETEBREAK", MseLoc.T("Delete break"), MseLoc.T("Delete a break by its proxy."),
                    MseGlyph.Break, MseBadge.Delete, MseIcons.Breaks),
                new MseButton("MSE_REFRESHBREAKS", MseLoc.T("Refresh"), MseLoc.T("Rebuild break proxies and overlays."),
                    MseGlyph.Marker, MseBadge.Refresh, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Small(
                new MseButton("MSE_SAVEBREAKS", MseLoc.T("Save"), MseLoc.T("Write the break model to the drawing."),
                    MseGlyph.Marker, MseBadge.Save, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Big(new MseButton("MSE_REBUILD", MseLoc.T("Rebuild corridor"),
                MseLoc.T("Rebuild the corridors once, after all link, break and elevation edits (automatic rebuild is off while editing)."),
                MseGlyph.Corridor, MseBadge.Refresh, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Big(new MseButton("MSE_GEOGRIDS", MseLoc.T("Geogrids"),
                MseLoc.T("Show, update or delete the geogrids of all links: polylines in the model (face line only) and two-point lines in the profile view. Once drawn, they follow the corridor and the profile view."),
                MseGlyph.Layers, MseBadge.Refresh, MseIcons.Breaks)));
            breaks.Columns.Add(MseColumn.Big(new MseButton("MSE_TARGETS", MseLoc.T("Region targets"),
                MseLoc.T("Set one target slot of one applied element (profile, alignment, surface or drawing object) for all regions of a corridor."),
                MseGlyph.Corridor, MseBadge.Gear, MseIcons.Breaks)));
            panels.Add(breaks);

            // ---------------- Сечения коридора на профиле ----------------
            var sections = new MsePanelDef { Id = "MSE_PANEL_SECTIONS", Title = MseLoc.T("Corridor sections on profile") };
            sections.Columns.Add(MseColumn.Big(new MseButton("MSE_SECTIONMARKS", MseLoc.T("Place sections"),
                MseLoc.T("Place section marks on the profile from sample lines."),
                MseGlyph.Section, MseBadge.Plus, MseIcons.Sections)));
            sections.Columns.Add(MseColumn.Big(new MseButton("MSE_SECTIONMARKEDIT", MseLoc.T("Edit marks"),
                MseLoc.T("Block, flip, delete and refresh of section marks."),
                MseGlyph.Section, MseBadge.Edit, MseIcons.Sections)));
            sections.Columns.Add(MseColumn.Big(new MseButton("MSE_SECTIONEDITOR", MseLoc.T("Section editor"),
                MseLoc.T("Wall section builder window: templates, nodes, preview, creating a package for Civil 3D."),
                MseGlyph.Section, MseBadge.Gear, MseIcons.Sections)));
            panels.Add(sections);

            // ---------------- Коридор ----------------
            // На ленте оставлена одна команда; прочие (поверхности, переименование подсборок,
            // нарезка, ступени, очистка экспорта) в коде есть, но с ленты убраны как неактуальные.
            var corridor = new MsePanelDef { Id = "MSE_PANEL_CORRIDOR", Title = MseLoc.T("Corridor") };
            corridor.Columns.Add(MseColumn.Big(new MseButton("MSE_ExtractCorridorPolylines", MseLoc.T("Polylines"),
                MseLoc.T("Polylines from the corridor grouped by Z."),
                MseGlyph.Corridor, MseBadge.Project, MseIcons.Corridor)));
            panels.Add(corridor);

            // ---------------- Ведомости и свойства ----------------
            var reports = new MsePanelDef { Id = "MSE_PANEL_REPORTS", Title = MseLoc.T("Schedules and properties") };
            reports.Columns.Add(MseColumn.Big(new MseButton("MSE_MATERIALS", MseLoc.T("Materials"),
                MseLoc.T("Materials from the corridor by the quantity codes: overlap coefficients, region tables under the profile, summary table, Excel."),
                MseGlyph.List, MseBadge.Plus, MseIcons.Reports)));
            reports.Columns.Add(MseColumn.Small(
                new MseButton("MSE_MATERIALSREFRESH", MseLoc.T("Refresh tables"), MseLoc.T("Recalculate all material tables of the drawing."),
                    MseGlyph.Table, MseBadge.Refresh, MseIcons.Reports),
                new MseButton("MSE_AddGeoPropsToPropertySet", MseLoc.T("Geo props"), MseLoc.T("Add geometric properties to a property set."),
                    MseGlyph.Table, MseBadge.Gear, MseIcons.Reports)));
            panels.Add(reports);

            // ---------------- Общее ----------------
            var general = new MsePanelDef { Id = "MSE_PANEL_GENERAL", Title = MseLoc.T("General") };
            general.Columns.Add(MseColumn.Big(new MseButton("PTP", MseLoc.T("Point by profile"),
                MseLoc.T("Transparent command: from inside any command, at a point prompt, click a station and elevation on the profile view - the point lands in plan. Works while another command is running."),
                MseGlyph.Crosshair, MseBadge.None, MseIcons.General, transparent: true)));
            general.Columns.Add(MseColumn.Small(
                new MseButton("PTPOFF", MseLoc.T("Turn off"), MseLoc.T("Turn off the \"Point by profile\" mode."),
                    MseGlyph.Crosshair, MseBadge.Delete, MseIcons.General, transparent: true)));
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
        public const string TabTitle = "MSE Wall";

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

            string tabTitle = MseLoc.T(TabTitle);
            var tab = new RibbonTab { Id = TabId, Title = tabTitle, Name = tabTitle };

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
