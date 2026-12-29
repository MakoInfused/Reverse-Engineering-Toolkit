using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>Picks a color out of the 32768 the console can show.</summary>
    public static class ColorDialog
    {
        public static Rgb? Ask(DependencyObject owner, Rgb color)
        {
            var window = new DialogWindow(owner, "Edit color");
            var before = new Border { Background = new SolidColorBrush(HexColorSwatch.ToColor(color)), CornerRadius = new CornerRadius(6, 0, 0, 6), ToolTip = "Before" };
            var after = new Border { CornerRadius = new CornerRadius(0, 6, 6, 0), ToolTip = "After" };
            Grid.SetColumn(after, 1);
            window.Add(new Grid
            {
                Height = 56,
                Margin = new Thickness(0, 14, 0, 10),
                ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() },
                Children = { before, after }
            });

            var sliders = new[] { CreateSlider(color.R), CreateSlider(color.G), CreateSlider(color.B) };
            var code = new TextBox { MaxLength = 7, Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
            var current = color;
            bool updating = false;

            void Show(bool showCode)
            {
                updating = true;
                current = Rgb.FromSnes(current.ToSnes());
                after.Background = new SolidColorBrush(HexColorSwatch.ToColor(current));
                sliders[0].Value = current.R >> 3;
                sliders[1].Value = current.G >> 3;
                sliders[2].Value = current.B >> 3;
                if (showCode) code.Text = current.ToString();
                updating = false;
            }

            string[] names = { "Red", "Green", "Blue" };
            for (int i = 0; i < 3; i++)
            {
                sliders[i].ValueChanged += (s, e) =>
                {
                    if (updating) return;
                    current = Rgb.FromSnes((ushort)((int)sliders[2].Value << 10 | (int)sliders[1].Value << 5 | (int)sliders[0].Value));
                    Show(true);
                };
                window.Add(Row(names[i], sliders[i]));
            }
            code.TextChanged += (s, e) =>
            {
                if (updating || !int.TryParse(code.Text.TrimStart('#'), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value) || code.Text.TrimStart('#').Length != 6) return;
                current = new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
                Show(false);
            };
            window.Add(Row("Code", code));

            window.AddButton("OK", true, false);
            window.AddButton("Cancel", false, true);
            Show(true);
            return window.ShowDialog() == true ? current : (Rgb?)null;
        }

        private static Slider CreateSlider(byte channel) => new Slider
        {
            Maximum = 31,
            Value = channel >> 3,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            LargeChange = 4,
            Width = 260,
            VerticalAlignment = VerticalAlignment.Center
        };

        private static UIElement Row(string label, FrameworkElement control)
        {
            var text = new TextBlock { Text = label, Width = 64, VerticalAlignment = VerticalAlignment.Center };
            return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { text, control } };
        }
    }
}
