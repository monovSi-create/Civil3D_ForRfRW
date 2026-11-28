using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MseSa.Editor
{
    /// <summary>Мелкие конструкторы элементов: интерфейс строится кодом, и без них он был бы вдвое длиннее.</summary>
    internal interface IRefreshable
    {
        /// <summary>quiet — правку только что подтвердило поле этой же панели: детали не пересоздавать.</summary>
        void Refresh(bool quiet);
    }

    internal static class Ui
    {
        /// <summary>Истина, пока поле ввода отдаёт значение в модель.</summary>
        public static bool Committing;

        public static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x2F, 0x6B, 0x9A));
        public static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77));
        public static readonly Brush ErrorBorder = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
        public static readonly Brush NormalBorder = new SolidColorBrush(Color.FromRgb(0xAB, 0xAD, 0xB3));

        public static TextBlock Text(string text, double size = 12, bool bold = false, Brush brush = null)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = brush ?? Brushes.Black,
                TextWrapping = TextWrapping.Wrap
            };
        }

        public static Button Button(string text, Action click, string tip = null)
        {
            var b = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0) };
            if (tip != null) b.ToolTip = tip;
            b.Click += (s, e) => click();
            return b;
        }

        /// <summary>
        /// Поле ввода: значение применяется при уходе фокуса или по Enter, а не на каждую букву — правка
        /// модели перестраивает узлы и предпросмотр, и делать это посреди набора незачем.
        /// validate возвращает текст ошибки или null: поле краснеет, ошибка — в подсказке.
        /// </summary>
        public static TextBox Field(string value, Action<string> commit, Func<string, string> validate = null,
                                    bool multiline = false)
        {
            var box = new TextBox
            {
                Text = value ?? "",
                Padding = new Thickness(3, 2, 3, 2),
                BorderBrush = NormalBorder,
                AcceptsReturn = multiline,
                TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
                MinHeight = multiline ? 54 : 0
            };

            string committed = box.Text;
            Action check = () =>
            {
                string error = validate == null ? null : validate(box.Text);
                box.BorderBrush = error == null ? NormalBorder : ErrorBorder;
                box.ToolTip = error;
            };

            check();

            Action apply = () =>
            {
                if (box.Text == committed) return;
                committed = box.Text;
                bool was = Committing;
                Committing = true;
                try { commit(box.Text); }
                finally { Committing = was; }
            };

            box.TextChanged += (s, e) => check();
            box.LostKeyboardFocus += (s, e) => apply();
            box.KeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter && !multiline) apply();
            };
            return box;
        }

        public static CheckBox Check(string text, bool value, Action<bool> changed)
        {
            var c = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 2, 0, 2) };
            c.Click += (s, e) => changed(c.IsChecked == true);
            return c;
        }

        public static ComboBox Combo(IEnumerable<string> items, string selected, Action<string> changed)
        {
            var c = new ComboBox { Padding = new Thickness(3, 2, 3, 2) };
            foreach (string i in items) c.Items.Add(i);
            c.SelectedItem = selected;
            c.SelectionChanged += (s, e) =>
            {
                if (c.SelectedItem != null) changed((string)c.SelectedItem);
            };
            return c;
        }
    }

    /// <summary>Двухколоночная форма: подпись слева, поле справа.</summary>
    internal sealed class FormPanel : Grid
    {
        private int _row;

        public FormPanel()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        public void Row(string label, UIElement element, string tip = null)
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock t = Ui.Text(label, 11.5, false, Ui.Muted);
            t.Margin = new Thickness(0, 6, 8, 0);
            t.VerticalAlignment = VerticalAlignment.Top;
            if (tip != null) t.ToolTip = tip;
            SetRow(t, _row);
            SetColumn(t, 0);
            Children.Add(t);

            var fe = element as FrameworkElement;
            if (fe != null) fe.Margin = new Thickness(0, 3, 0, 3);
            SetRow(element, _row);
            SetColumn(element, 1);
            Children.Add(element);
            _row++;
        }

        public void Wide(UIElement element)
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SetRow(element, _row);
            SetColumn(element, 0);
            SetColumnSpan(element, 2);
            Children.Add(element);
            _row++;
        }
    }
}
