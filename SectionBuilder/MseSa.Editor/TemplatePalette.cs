using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using MseSa.Model;
using MseSa.Templates;

namespace MseSa.Editor
{
    /// <summary>
    /// Левая панель: наборы заготовок («Общее», «Облицовочные элементы», «Армирующие элементы», «Слои засыпки»,
    /// «Основание») вкладками в столбец. Двойной щелчок или «Добавить в модель» склеивает заготовку с моделью.
    /// Последняя строка каждого набора — «Добавить…»: она открывает конструктор своего шаблона из точек, связей и фигур.
    /// Свои шаблоны лежат в %APPDATA%\MSE\Templates (по файлу на шаблон, вкладка записана внутри) и показываются
    /// в своём наборе со звёздочкой; удалить такой — кнопкой, клавишей Delete или из меню правой кнопки.
    /// </summary>
    internal sealed class TemplatePalette : Grid
    {
        private readonly EditorSession _session;
        private readonly TabControl _tabs = new TabControl { TabStripPlacement = Dock.Left };
        private readonly TextBlock _description = Ui.Text("", 11.5, false, Ui.Muted);
        private readonly Dictionary<TemplateTab, ListBox> _lists = new Dictionary<TemplateTab, ListBox>();
        private readonly Dictionary<Template, string> _files = new Dictionary<Template, string>();
        private readonly Button _addButton;
        private Button _deleteButton;

        public static string UserFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MSE", "Templates");
            }
        }

        public TemplatePalette(EditorSession session)
        {
            _session = session;
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var tabs = new[]
            {
                new KeyValuePair<string, TemplateTab>("Общее", TemplateTab.Common),
                new KeyValuePair<string, TemplateTab>("Облицовочные элементы", TemplateTab.Facing),
                new KeyValuePair<string, TemplateTab>("Армирующие элементы", TemplateTab.Reinforcement),
                new KeyValuePair<string, TemplateTab>("Слои засыпки", TemplateTab.Fill),
                new KeyValuePair<string, TemplateTab>("Основание", TemplateTab.Base)
            };

            var user = LoadUserTemplates();
            foreach (KeyValuePair<string, TemplateTab> t in tabs)
            {
                var templates = TemplateLibrary.OfTab(t.Value).Select(x => new Entry(x, false)).ToList();
                foreach (KeyValuePair<Template, string> u in user.Where(u => u.Key.Tab == t.Value))
                {
                    _files[u.Key] = u.Value;
                    templates.Add(new Entry(u.Key, true));
                }

                AddTab(Loc.T(t.Key), t.Value, templates);
            }

            SetRow(_tabs, 0);
            Children.Add(_tabs);

            _addButton = Ui.Button(Loc.T("Добавить в модель"), AddSelected, Loc.T("Склеить выбранную заготовку с моделью: шаги группой, параметры и цели по имени"));

            _deleteButton = Ui.Button(Loc.T("Удалить"), DeleteSelected, Loc.T("Удалить свой шаблон (со звёздочкой)"));

            var bottom = new StackPanel { Margin = new Thickness(6) };
            bottom.Children.Add(_description);
            bottom.Children.Add(new WrapPanel
            {
                Margin = new Thickness(0, 6, 0, 0),
                Children =
                {
                    _addButton,
                    Ui.Button(Loc.T("Из файла…"), AddFromFile, Loc.T("Заготовка из JSON-файла")),
                    _deleteButton
                }
            });
            SetRow(bottom, 1);
            Children.Add(bottom);

            _tabs.SelectionChanged += (s, e) => ShowDescription();
            ShowDescription();
        }

        private void AddTab(string header, TemplateTab tab, List<Entry> templates)
        {
            var list = new ListBox { BorderThickness = new Thickness(0) };
            foreach (Entry e in templates) list.Items.Add(e);
            list.Items.Add(new Entry(null, false));      // последняя строка — «Добавить…»

            list.SelectionChanged += (s, e) => ShowDescription();
            list.MouseDoubleClick += (s, e) => AddSelected();
            // Меню должно существовать ДО щелчка: созданное в обработчике открытия WPF не показывает.
            var menu = new ContextMenu();
            var del = new MenuItem { Header = Loc.T("Удалить шаблон") };
            del.Click += (s, e) => DeleteSelected();
            menu.Items.Add(del);
            list.ContextMenu = menu;
            list.ContextMenuOpening += (s, e) =>
            {
                var entry = list.SelectedItem as Entry;
                if (entry == null || !entry.IsUser) e.Handled = true;
            };
            list.KeyDown += (s, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Delete) return;
                DeleteSelected();
                e.Handled = true;
            };
            _lists[tab] = list;
            _tabs.Items.Add(new TabItem { Header = header, Content = list, Tag = tab, Padding = new Thickness(10, 6, 10, 6) });
        }

        private sealed class Entry
        {
            public readonly Template Template;      // null — строка «Добавить…»
            public readonly bool IsUser;
            public Entry(Template t, bool user) { Template = t; IsUser = user; }

            public override string ToString()
            {
                if (Template == null) return "＋ " + Loc.T("Добавить…");
                return (IsUser ? "★ " : "") + Loc.T(Template.Display);
            }
        }

        private Entry CurrentEntry()
        {
            var tab = _tabs.SelectedItem as TabItem;
            if (tab == null) return null;
            return ((ListBox)tab.Content).SelectedItem as Entry;
        }

        private TemplateTab CurrentTab()
        {
            var tab = _tabs.SelectedItem as TabItem;
            return tab == null ? TemplateTab.Common : (TemplateTab)tab.Tag;
        }

        private void ShowDescription()
        {
            Entry e = CurrentEntry();
            if (_deleteButton != null)
                _deleteButton.Visibility = e != null && e.IsUser ? Visibility.Visible : Visibility.Collapsed;
            if (e == null) { _description.Text = Loc.T("Выберите заготовку."); SetButton(false); return; }

            SetButton(e.Template == null);
            if (e.Template == null)
            {
                _description.Text = Loc.T("Создать свой шаблон из точек, связей и фигур, как в Subassembly Composer.");
                return;
            }

            Template t = e.Template;
            var sb = new StringBuilder(Loc.T(t.Description ?? ""));
            if (t.Requires.Count > 0) sb.Append(Loc.T("\nНужно от предыдущих: ") + string.Join(", ", t.Requires));
            if (t.Provides.Count > 0) sb.Append(Loc.T("\nВыдаёт: ") + string.Join(", ", t.Provides));
            _description.Text = sb.ToString();
        }

        private void SetButton(bool create)
        {
            if (_addButton != null) _addButton.Content = create ? Loc.T("Создать шаблон…") : Loc.T("Добавить в модель");
        }

        private void AddSelected()
        {
            Entry e = CurrentEntry();
            if (e == null) return;
            if (e.Template == null) { CreateTemplate(); return; }
            Add(e.Template);
        }

        public void Add(Template t)
        {
            try
            {
                _session.Edit(() => ModelComposer.Add(_session.Model, t));
            }
            catch (InvalidOperationException ex)
            {
                // Правка могла остановиться на полпути (параметр другого вида) — модель возвращается к снимку.
                _session.Rollback();
                MessageBox.Show(ex.Message, Loc.T("Заготовка не добавлена"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void AddFromFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Шаблон (*.json)|*.json"), Title = Loc.T("Заготовка из файла") };
            if (dlg.ShowDialog() != true) return;

            try
            {
                Add(TemplateJson.FromJson(File.ReadAllText(dlg.FileName, Encoding.UTF8)));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Loc.T("Файл не прочитан"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // ------------------------------------------------------------------
        //  СВОИ ШАБЛОНЫ
        // ------------------------------------------------------------------

        private void CreateTemplate()
        {
            TemplateTab tab = CurrentTab();
            string tabTitle = ((TabItem)_tabs.SelectedItem).Header as string ?? "";

            var dlg = new TemplateBuilderDialog(_session, tabTitle)
            {
                Owner = Window.GetWindow(this)
            };
            if (dlg.ShowDialog() != true || dlg.Result == null) return;

            try
            {
                Template t = dlg.Result;
                t.Tab = tab;
                Store(t);
                if (dlg.AddToModel) Add(t);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Loc.T("Шаблон не сохранён"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static List<KeyValuePair<Template, string>> LoadUserTemplates()
        {
            var list = new List<KeyValuePair<Template, string>>();
            try
            {
                if (Directory.Exists(UserFolder))
                    foreach (string f in Directory.GetFiles(UserFolder, "*.json").OrderBy(x => x))
                    {
                        try { list.Add(new KeyValuePair<Template, string>(TemplateJson.FromJson(File.ReadAllText(f, Encoding.UTF8)), f)); }
                        catch (Exception) { /* битый файл не должен ломать палитру */ }
                    }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>
        /// Сохранить группу как шаблон: параметры и цели, которые она читает, копируются в шаблон,
        /// переменные верхнего уровня, которые она читает и пишет, становятся «нужно» и «выдаёт».
        /// Шаблон появляется в наборе tab перед строкой «Добавить…».
        /// </summary>
        public Template SaveGroupAsTemplate(GroupStep group, string display, TemplateTab tab)
        {
            SectionModel m = _session.Model;
            var outer = new HashSet<string>(m.Steps.OfType<LetStep>().Select(l => l.Name), StringComparer.Ordinal);
            DefUse.Info info = DefUse.Analyze(group, outer);

            var t = new Template
            {
                Id = "user." + Guid.NewGuid().ToString("N").Substring(0, 8),
                Display = display,
                Tab = tab,
                Description = group.Comment
            };

            foreach (string read in info.Reads)
            {
                string name = read.StartsWith("has.", StringComparison.Ordinal) ? read.Substring(4) : read;

                ParamDef p = m.FindParam(name);
                if (p != null && t.Body.FindParam(name) == null) { t.Body.Params.Add(ModelJson.CloneParam(p)); continue; }

                TargetDef target = m.FindTarget(name);
                if (target != null && t.Body.FindTarget(name) == null) { t.Body.Targets.Add(ModelJson.CloneTarget(target)); continue; }

                if (outer.Contains(read) && !t.Requires.Contains(read)) t.Requires.Add(read);
            }

            foreach (string w in info.Writes) t.Provides.Add(w);
            // Компонент со своим началом сохраняется вместе с ним, иначе точки разъехались бы.
            t.Body.Steps.AddRange(ModelJson.CloneSteps(group.HasOrigin ? new List<Step> { group } : group.Body));

            Store(t);
            return t;
        }

        private void Store(Template t)
        {
            Directory.CreateDirectory(UserFolder);
            string file = UniqueFile(t.Display);
            File.WriteAllText(file, TemplateJson.ToJson(t), new UTF8Encoding(false));
            _files[t] = file;

            ListBox list = _lists[t.Tab];
            var entry = new Entry(t, true);
            list.Items.Insert(list.Items.Count - 1, entry);
            ShowTab(t.Tab);
            list.SelectedItem = entry;
        }

        private static string UniqueFile(string display)
        {
            string name = Safe(display);
            string file = Path.Combine(UserFolder, name + ".json");
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(UserFolder, name + " (" + i + ").json");
            return file;
        }

        private static string Safe(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return string.IsNullOrWhiteSpace(name) ? "template" : name.Trim();
        }

        private void DeleteSelected()
        {
            Entry entry = CurrentEntry();
            if (entry == null || !entry.IsUser) return;
            DeleteUserTemplate((ListBox)((TabItem)_tabs.SelectedItem).Content, entry);
            ShowDescription();
        }

        private void DeleteUserTemplate(ListBox list, Entry entry)
        {
            if (MessageBox.Show(Loc.F("Удалить шаблон «{0}»?", Loc.T(entry.Template.Display)), Loc.T("Удалить шаблон"),
                                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            try
            {
                string file;
                if (_files.TryGetValue(entry.Template, out file) && File.Exists(file)) File.Delete(file);
                _files.Remove(entry.Template);
                list.Items.Remove(entry);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Loc.T("Шаблон не удалён"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public void ShowTab(TemplateTab tab)
        {
            foreach (TabItem item in _tabs.Items)
                if ((TemplateTab)item.Tag == tab) { _tabs.SelectedItem = item; break; }
        }
    }
}
