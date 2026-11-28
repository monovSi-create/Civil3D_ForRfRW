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
    /// Левая панель: вкладки заготовок («Облицовочные элементы», «Армирующие элементы», «Слои засыпки»,
    /// «Основание», плюс «Общее» и «Мои»). Двойной щелчок или «Добавить» склеивает заготовку с моделью.
    /// «Мои» — шаблоны пользователя из папки %APPDATA%\MSE\Templates: туда сохраняется выбранная группа шагов.
    /// </summary>
    internal sealed class TemplatePalette : Grid
    {
        private readonly EditorSession _session;
        private readonly TabControl _tabs = new TabControl();
        private readonly TextBlock _description = Ui.Text("", 11.5, false, Ui.Muted);
        private readonly Dictionary<string, ListBox> _lists = new Dictionary<string, ListBox>();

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

            foreach (KeyValuePair<string, TemplateTab> t in tabs)
                AddTab(t.Key, TemplateLibrary.OfTab(t.Value));

            AddTab("Мои", LoadUserTemplates());

            SetRow(_tabs, 0);
            Children.Add(_tabs);

            var bottom = new StackPanel { Margin = new Thickness(6) };
            bottom.Children.Add(_description);
            bottom.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 6, 0, 0),
                Children =
                {
                    Ui.Button("Добавить в модель", AddSelected, "Склеить выбранную заготовку с моделью: шаги группой, параметры и цели по имени"),
                    Ui.Button("Из файла…", AddFromFile, "Заготовка из JSON-файла")
                }
            });
            SetRow(bottom, 1);
            Children.Add(bottom);

            _tabs.SelectionChanged += (s, e) => ShowDescription();
        }

        private void AddTab(string header, List<Template> templates)
        {
            var list = new ListBox { BorderThickness = new Thickness(0) };
            foreach (Template t in templates) list.Items.Add(new Entry(t));

            list.SelectionChanged += (s, e) => ShowDescription();
            list.MouseDoubleClick += (s, e) => AddSelected();
            _lists[header] = list;
            _tabs.Items.Add(new TabItem { Header = header, Content = list });
        }

        private sealed class Entry
        {
            public readonly Template Template;
            public Entry(Template t) { Template = t; }
            public override string ToString() { return Template.Display; }
        }

        private Template Current()
        {
            var tab = _tabs.SelectedItem as TabItem;
            if (tab == null) return null;
            var entry = ((ListBox)tab.Content).SelectedItem as Entry;
            return entry == null ? null : entry.Template;
        }

        private void ShowDescription()
        {
            Template t = Current();
            if (t == null) { _description.Text = "Выберите заготовку."; return; }

            var sb = new StringBuilder(t.Description ?? "");
            if (t.Requires.Count > 0) sb.Append("\nНужно от предыдущих: " + string.Join(", ", t.Requires));
            if (t.Provides.Count > 0) sb.Append("\nВыдаёт: " + string.Join(", ", t.Provides));
            _description.Text = sb.ToString();
        }

        private void AddSelected()
        {
            Template t = Current();
            if (t == null) return;
            Add(t);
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
                MessageBox.Show(ex.Message, "Заготовка не добавлена", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void AddFromFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Шаблон (*.json)|*.json", Title = "Заготовка из файла" };
            if (dlg.ShowDialog() != true) return;

            try
            {
                Add(TemplateJson.FromJson(File.ReadAllText(dlg.FileName, Encoding.UTF8)));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Файл не прочитан", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // ------------------------------------------------------------------
        //  МОИ ШАБЛОНЫ
        // ------------------------------------------------------------------

        private static List<Template> LoadUserTemplates()
        {
            var list = new List<Template>();
            try
            {
                if (Directory.Exists(UserFolder))
                    foreach (string f in Directory.GetFiles(UserFolder, "*.json").OrderBy(x => x))
                    {
                        try { list.Add(TemplateJson.FromJson(File.ReadAllText(f, Encoding.UTF8))); }
                        catch (Exception) { /* битый файл не должен ломать палитру */ }
                    }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>
        /// Сохранить группу как шаблон: параметры и цели, которые она читает, копируются в шаблон,
        /// переменные верхнего уровня, которые она читает и пишет, становятся «нужно» и «выдаёт».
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
            t.Body.Steps.AddRange(ModelJson.CloneSteps(group.Body));

            Directory.CreateDirectory(UserFolder);
            string file = Path.Combine(UserFolder, Safe(display) + ".json");
            File.WriteAllText(file, TemplateJson.ToJson(t), new UTF8Encoding(false));

            // Новая заготовка сразу появляется на вкладке «Мои».
            _lists["Мои"].Items.Add(new Entry(t));
            return t;
        }

        private static string Safe(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return string.IsNullOrWhiteSpace(name) ? "template" : name.Trim();
        }

        public void ShowMine()
        {
            _tabs.SelectedIndex = _tabs.Items.Count - 1;
        }
    }
}
