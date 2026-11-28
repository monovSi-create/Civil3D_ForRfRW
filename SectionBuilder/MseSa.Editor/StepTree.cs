using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MseSa.Model;
using MseSa.Templates;

namespace MseSa.Editor
{
    /// <summary>
    /// Дерево шагов модели: всё, что на схеме свёрнуто в узел группы, здесь раскрыто. Здесь же добавляются,
    /// переставляются, копируются и удаляются шаги на любой глубине и сохраняется группа как шаблон.
    /// </summary>
    internal sealed class StepTree : Grid
    {
        private readonly EditorSession _session;
        private readonly TreeView _tree = new TreeView { BorderThickness = new Thickness(0) };
        private readonly ComboBox _kind;
        private readonly Func<TemplatePalette> _palette;
        private bool _rebuilding;

        private static readonly string[] KindNames = { "Переменная", "Точка", "Связь", "Контур", "Цикл", "Условие", "Группа" };

        public StepTree(EditorSession session, Func<TemplatePalette> palette)
        {
            _session = session;
            _palette = palette;

            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _kind = new ComboBox { Width = 105, Margin = new Thickness(0, 0, 6, 0) };
            foreach (string k in KindNames) _kind.Items.Add(Loc.T(k));
            _kind.SelectedIndex = 1;

            var bar = new WrapPanel { Margin = new Thickness(4) };
            bar.Children.Add(_kind);
            bar.Children.Add(Ui.Button(Loc.T("+ после"), () => Add(false), Loc.T("Добавить после выбранного шага")));
            bar.Children.Add(Ui.Button(Loc.T("+ внутрь"), () => Add(true), Loc.T("Добавить внутрь выбранной группы, цикла или условия")));
            bar.Children.Add(Ui.Button("↑", () => Move(-1), Loc.T("Выше (раньше выполняется)")));
            bar.Children.Add(Ui.Button("↓", () => Move(1), Loc.T("Ниже (позже выполняется)")));
            bar.Children.Add(Ui.Button(Loc.T("Копия"), Duplicate));
            bar.Children.Add(Ui.Button(Loc.T("Удалить"), Delete));
            bar.Children.Add(Ui.Button(Loc.T("В шаблон…"), SaveAsTemplate, Loc.T("Сохранить выбранную группу как свой шаблон")));
            SetRow(bar, 0);
            Children.Add(bar);

            SetRow(_tree, 1);
            Children.Add(_tree);

            _tree.SelectedItemChanged += (s, e) =>
            {
                if (_rebuilding) return;
                var item = _tree.SelectedItem as TreeViewItem;
                _session.Select(item == null ? null : item.Tag as Step);
            };
        }

        public void Rebuild()
        {
            _rebuilding = true;
            _tree.Items.Clear();
            foreach (Step s in _session.Model.Steps) _tree.Items.Add(MakeItem(s));
            _rebuilding = false;
            UpdateSelection();
        }

        private TreeViewItem MakeItem(Step s)
        {
            var item = new TreeViewItem
            {
                Tag = s,
                IsExpanded = true,
                Header = (s.Disabled ? "⊘ " : "") + StepOps.Kind(s) + ": " + StepOps.Title(s) + "   " + (s.Disabled ? Loc.T("(выключен)") : StepOps.Summary(s)),
                Opacity = s.Disabled ? 0.5 : 1.0
            };

            var iff = s as IfStep;
            if (iff != null)
            {
                item.Items.Add(Branch(Loc.T("то"), iff.Then));
                if (iff.Else.Count > 0) item.Items.Add(Branch(Loc.T("иначе"), iff.Else));
                return item;
            }

            foreach (List<Step> child in StepOps.Children(s))
                foreach (Step c in child) item.Items.Add(MakeItem(c));
            return item;
        }

        private TreeViewItem Branch(string title, List<Step> steps)
        {
            var b = new TreeViewItem { Header = title, IsExpanded = true, Focusable = false, Foreground = Ui.Muted };
            foreach (Step c in steps) b.Items.Add(MakeItem(c));
            return b;
        }

        public void UpdateSelection()
        {
            _rebuilding = true;
            TreeViewItem found = Find(_tree.Items, _session.Selected);
            if (found != null) found.IsSelected = true;
            else if (_tree.SelectedItem is TreeViewItem) ((TreeViewItem)_tree.SelectedItem).IsSelected = false;
            _rebuilding = false;
        }

        private static TreeViewItem Find(ItemCollection items, Step target)
        {
            if (target == null) return null;

            foreach (object o in items)
            {
                var item = o as TreeViewItem;
                if (item == null) continue;
                if (ReferenceEquals(item.Tag, target)) return item;

                TreeViewItem inner = Find(item.Items, target);
                if (inner != null) return inner;
            }

            return null;
        }

        // ------------------------------------------------------------------
        //  ДЕЙСТВИЯ
        // ------------------------------------------------------------------

        private Step NewStep()
        {
            var taken = new HashSet<string>(StepOps.All(_session.Model.Steps).Select(StepOps.Title));
            Func<string, string> unique = prefix => { for (int i = 1; ; i++) if (!taken.Contains(prefix + i)) return prefix + i; };

            switch (_kind.SelectedIndex < 0 ? "" : KindNames[_kind.SelectedIndex])
            {
                case "Переменная": return new LetStep { Name = unique("v"), Value = "0" };
                case "Точка": return new PointStep { Name = unique("P"), Offset = "0", Elevation = "0" };
                case "Связь": return new LinkStep { Codes = { "Линия" } };
                case "Контур": return new PathStep { Closed = true };
                case "Цикл": return new RepeatStep { Var = "i", Count = "3" };
                case "Условие": return new IfStep { Cond = "true" };
                default: return new GroupStep { Name = Loc.T("Группа") };
            }
        }

        private void Add(bool inside)
        {
            Step created = NewStep();
            Step sel = _session.Selected;

            _session.Edit(() =>
            {
                if (inside && sel != null)
                {
                    List<Step> target = null;
                    var g = sel as GroupStep; if (g != null) target = g.Body;
                    var r = sel as RepeatStep; if (r != null) target = r.Body;
                    var i = sel as IfStep; if (i != null) target = i.Then;

                    if (target != null) { target.Add(created); return; }
                }

                StepOps.InsertAfter(_session.Model, sel, created);
            });

            _session.Select(created);
        }

        private void Move(int delta)
        {
            Step sel = _session.Selected;
            if (sel == null) return;
            _session.Edit(() => StepOps.Move(_session.Model, sel, delta));
        }

        private void Duplicate()
        {
            Step sel = _session.Selected;
            if (sel == null) return;

            Step copy = null;
            _session.Edit(() => copy = StepOps.Duplicate(_session.Model, sel));
            if (copy != null) _session.Select(copy);
        }

        private void Delete()
        {
            Step sel = _session.Selected;
            if (sel == null) return;

            if (StepOps.Count(new List<Step> { sel }) > 6 &&
                MessageBox.Show(Loc.T("Удалить «") + StepOps.Title(sel) + Loc.T("» со всем содержимым?"), Loc.T("Удаление шага"),
                                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            _session.Edit(() => StepOps.Delete(_session.Model, sel));
        }

        private void SaveAsTemplate()
        {
            var group = _session.Selected as GroupStep;
            if (group == null || _session.Model.Steps.IndexOf(group) < 0)
            {
                MessageBox.Show(Loc.T("Выберите группу верхнего уровня: в шаблон сохраняются целые группы."),
                                Loc.T("Шаблон"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            TemplateTab tab;
            string name = PromptTemplate(group.Name, out tab);
            if (name == null) return;

            try
            {
                Template saved = _palette().SaveGroupAsTemplate(group, name, tab);
                _palette().ShowTab(saved.Tab);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Loc.T("Шаблон не сохранён"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // Небольшое окно: название и вкладка шаблона.
        private static string PromptTemplate(string suggested, out TemplateTab tab)
        {
            tab = TemplateTab.Base;

            var name = new TextBox { Text = suggested, Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(3) };
            var tabs = new ComboBox { Margin = new Thickness(0, 4, 0, 10) };
            var map = new Dictionary<string, TemplateTab>
            {
                { Loc.T("Общее"), TemplateTab.Common }, { Loc.T("Облицовочные элементы"), TemplateTab.Facing },
                { Loc.T("Армирующие элементы"), TemplateTab.Reinforcement }, { Loc.T("Слои засыпки"), TemplateTab.Fill },
                { Loc.T("Основание"), TemplateTab.Base }
            };
            foreach (string k in map.Keys) tabs.Items.Add(k);
            tabs.SelectedIndex = 4;

            bool ok = false;
            var win = new Window
            {
                Title = Loc.T("Сохранить как шаблон"),
                Width = 360, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false
            };
            var go = Ui.Button(Loc.T("Сохранить"), () => { ok = true; win.Close(); });
            go.IsDefault = true;

            win.Content = new StackPanel
            {
                Margin = new Thickness(14),
                Children =
                {
                    Ui.Text(Loc.T("Название шаблона")), name,
                    Ui.Text(Loc.T("Вкладка, в которой будет предложен шаблон")), tabs,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { go, Ui.Button(Loc.T("Отмена"), () => win.Close()) } }
                }
            };

            win.Owner = Application.Current == null ? null : Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
            win.ShowDialog();

            if (!ok || string.IsNullOrWhiteSpace(name.Text)) return null;
            tab = map[(string)tabs.SelectedItem];
            return name.Text.Trim();
        }
    }
}
