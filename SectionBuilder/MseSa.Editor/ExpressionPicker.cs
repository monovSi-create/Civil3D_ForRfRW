using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MseSa.Model;
using MseSa.Validation;

namespace MseSa.Editor
{
    /// <summary>
    /// Кнопка «▾» у поля выражения: вставить параметр (для числа) или условие по параметру и цели
    /// (для решения). Параметр или цель можно тут же завести или взять из открытой конструкции.
    /// </summary>
    internal static class ExpressionPicker
    {
        public static UIElement Wrap(TextBox box, EditorSession session, Func<SectionModel> library, bool condition,
                                     Action<string> set)
        {
            var button = new Button
            {
                Content = "▾", Width = 24, Margin = new Thickness(3, 0, 0, 0),
                ToolTip = condition ? Loc.T("Условие по параметру или цели") : Loc.T("Подставить параметр")
            };
            button.Click += (s, e) =>
            {
                ContextMenu menu = condition ? ConditionMenu(button, session, library, set) : ValueMenu(button, session, library, box.Text, set);
                menu.PlacementTarget = button;
                menu.IsOpen = true;
            };

            var panel = new DockPanel();
            DockPanel.SetDock(button, Dock.Right);
            panel.Children.Add(button);
            panel.Children.Add(box);
            return panel;
        }

        // Параметры модели, за ними — те из конструкции, которых в модели ещё нет (при выборе копируются).
        private static IEnumerable<KeyValuePair<ParamDef, bool>> Params(SectionModel m, Func<SectionModel> library)
        {
            foreach (ParamDef p in m.Params) yield return new KeyValuePair<ParamDef, bool>(p, false);
            if (library != null)
                foreach (ParamDef p in library().Params.Where(p => m.FindParam(p.Name) == null && m.FindTarget(p.Name) == null))
                    yield return new KeyValuePair<ParamDef, bool>(p, true);
        }

        private static IEnumerable<KeyValuePair<TargetDef, bool>> Targets(SectionModel m, Func<SectionModel> library)
        {
            foreach (TargetDef t in m.Targets) yield return new KeyValuePair<TargetDef, bool>(t, false);
            if (library != null)
                foreach (TargetDef t in library().Targets.Where(t => m.FindTarget(t.Name) == null && m.FindParam(t.Name) == null))
                    yield return new KeyValuePair<TargetDef, bool>(t, true);
        }

        private static ContextMenu ValueMenu(UIElement owner, EditorSession session, Func<SectionModel> library,
                                             string current, Action<string> set)
        {
            var menu = new ContextMenu();
            foreach (KeyValuePair<ParamDef, bool> pair in Params(session.Model, library))
            {
                ParamDef p = pair.Key;
                if (p.Kind != ParamKind.Double && p.Kind != ParamKind.Long) continue;

                bool copy = pair.Value;
                Add(menu, p.DisplayOrName + "  (" + p.Name + ")" + (copy ? Loc.T(" — из конструкции") : ""), () => session.Edit(() =>
                {
                    if (copy) session.Model.Params.Add(ModelJson.CloneParam(p));
                    set(p.Name);
                }));
            }

            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            Add(menu, Loc.T("Новый параметр…"), () =>
            {
                // Число, уже стоящее в поле, становится значением по умолчанию.
                double value;
                if (!double.TryParse(current, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) value = 1.0;

                ParamDef created = NewParam(owner, session.Model, ParamKind.Double, value);
                if (created == null) return;
                session.Edit(() => { session.Model.Params.Add(created); set(created.Name); });
            });
            return menu;
        }

        private static ContextMenu ConditionMenu(UIElement owner, EditorSession session, Func<SectionModel> library,
                                                 Action<string> set)
        {
            var menu = new ContextMenu();
            foreach (KeyValuePair<TargetDef, bool> pair in Targets(session.Model, library))
            {
                TargetDef t = pair.Key;
                bool copy = pair.Value;
                Action<string> use = expression => session.Edit(() =>
                {
                    if (copy) session.Model.Targets.Add(ModelJson.CloneTarget(t));
                    set(expression);
                });
                string tail = copy ? Loc.T(" — из конструкции") : "";
                Add(menu, Loc.F("Цель «{0}» задана", t.DisplayOrName) + tail, () => use("has." + t.Name));
                Add(menu, Loc.F("Цель «{0}» не задана", t.DisplayOrName) + tail, () => use("!has." + t.Name));
            }

            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            foreach (KeyValuePair<ParamDef, bool> pair in Params(session.Model, library))
            {
                ParamDef p = pair.Key;
                if (p.Kind != ParamKind.Bool && p.Kind != ParamKind.Double && p.Kind != ParamKind.Long) continue;

                bool copy = pair.Value;
                bool flag = p.Kind == ParamKind.Bool;
                Add(menu, Loc.F(flag ? "Включён параметр «{0}»" : "Параметр «{0}» больше нуля", p.DisplayOrName) +
                          (copy ? Loc.T(" — из конструкции") : ""), () => session.Edit(() =>
                {
                    if (copy) session.Model.Params.Add(ModelJson.CloneParam(p));
                    set(flag ? p.Name : p.Name + " > 0");
                }));
            }

            menu.Items.Add(new Separator());
            Add(menu, Loc.T("Новый параметр да/нет…"), () =>
            {
                ParamDef created = NewParam(owner, session.Model, ParamKind.Bool, 0.0);
                if (created == null) return;
                session.Edit(() => { session.Model.Params.Add(created); set(created.Name); });
            });
            Add(menu, Loc.T("Новая цель-отметка…"), () => NewTarget(owner, session, TargetKind.Elevation, set));
            Add(menu, Loc.T("Новая цель-смещение…"), () => NewTarget(owner, session, TargetKind.Offset, set));
            return menu;
        }

        private static void Add(ContextMenu menu, string header, Action click)
        {
            // Подчёркивание в заголовке меню WPF считает клавишей доступа.
            var item = new MenuItem { Header = header.Replace("_", "__") };
            item.Click += (s, e) => click();
            menu.Items.Add(item);
        }

        private static ParamDef NewParam(UIElement owner, SectionModel m, ParamKind kind, double value)
        {
            string name, display;
            if (!Ask(owner, m, Loc.T("Новый параметр"), out name, out display)) return null;

            return new ParamDef
            {
                Name = name, Kind = kind, Display = display,
                Default = kind == ParamKind.Bool ? (object)true : value
            };
        }

        private static void NewTarget(UIElement owner, EditorSession session, TargetKind kind, Action<string> set)
        {
            string name, display;
            if (!Ask(owner, session.Model, Loc.T("Новая цель"), out name, out display)) return;

            session.Edit(() =>
            {
                session.Model.Targets.Add(new TargetDef { Name = name, Kind = kind, Display = display });
                set("has." + name);
            });
        }

        // Имя (идентификатор) и название для пользователя.
        private static bool Ask(UIElement owner, SectionModel m, string title, out string name, out string display)
        {
            var nameBox = new TextBox { Padding = new Thickness(3) };
            var displayBox = new TextBox { Padding = new Thickness(3) };
            TextBlock error = Ui.Text("", 11, false, Ui.ErrorBorder);

            var window = new Window
            {
                Title = title, Width = 380, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                Owner = Window.GetWindow(owner), WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
            };

            var ok = Ui.Button("OK", () =>
            {
                string n = nameBox.Text.Trim();
                if (!ModelValidator.IsIdentifier(n)) error.Text = Loc.T("латиница, цифры и _, не с цифры");
                else if (m.FindParam(n) != null || m.FindTarget(n) != null) error.Text = Loc.T("такое имя уже есть");
                else window.DialogResult = true;
            });
            ok.IsDefault = true;
            var cancel = Ui.Button(Loc.T("Отмена"), () => { });
            cancel.IsCancel = true;

            var form = new FormPanel { Margin = new Thickness(12) };
            form.Row(Loc.T("Имя"), nameBox, Loc.T("Идентификатор: он же имя в выражениях и в .atc"));
            form.Row(Loc.T("Название"), displayBox, Loc.T("Что видит пользователь в Civil 3D"));
            form.Wide(error);
            form.Wide(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
            window.Content = form;
            window.Loaded += (s, e) => nameBox.Focus();

            bool accepted = window.ShowDialog() == true;
            name = nameBox.Text.Trim();
            display = string.IsNullOrWhiteSpace(displayBox.Text) ? name : displayBox.Text.Trim();
            return accepted;
        }
    }
}
