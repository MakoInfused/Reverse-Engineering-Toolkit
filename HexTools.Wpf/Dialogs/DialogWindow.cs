using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace HexTools.Wpf
{
    /// <summary>A small themed window with a title, content and a row of buttons.</summary>
    public class DialogWindow : Window
    {
        private readonly StackPanel _buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 14, 20, 14) };
        private readonly StackPanel _body = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };

        public DialogWindow(DependencyObject owner, string title)
        {
            Title = title;
            Owner = FindOwner(owner);
            WindowStartupLocation = Owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.WidthAndHeight;
            MinWidth = 380;
            MaxWidth = 560;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = Owner == null;
            ThemeManager.Register(this);

            var bar = new Border { Child = _buttons, BorderThickness = new Thickness(0, 1, 0, 0) };
            bar.SetResourceReference(Border.BackgroundProperty, "Hex.Surface");
            bar.SetResourceReference(Border.BorderBrushProperty, "Hex.Border");
            DockPanel.SetDock(bar, Dock.Bottom);
            Content = new DockPanel { Children = { bar, _body } };

            var heading = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
            heading.SetResourceReference(StyleProperty, "Hex.Heading");
            _body.Children.Add(heading);
        }

        private static Window FindOwner(DependencyObject element)
        {
            var window = element as Window ?? (element == null ? null : GetWindow(element))
                ?? Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
            return window != null && window.IsVisible ? window : null;
        }

        public void Add(UIElement element) => _body.Children.Add(element);

        public void AddMessage(string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            block.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
            Add(block);
        }

        public Button AddButton(string text, bool isDefault, bool isCancel, Action click = null)
        {
            var button = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel, MinWidth = 88, Margin = new Thickness(8, 0, 0, 0) };
            if (isDefault) button.SetResourceReference(StyleProperty, "Hex.AccentButton");
            button.Click += (s, e) =>
            {
                if (click != null) click();
                else DialogResult = !isCancel;
            };
            _buttons.Children.Add(button);
            return button;
        }
    }

    /// <summary>Messages and questions.</summary>
    public static class Dialog
    {
        public static void Error(DependencyObject owner, string title, string text) => Message(owner, title, text);

        public static void Message(DependencyObject owner, string title, string text)
        {
            var window = new DialogWindow(owner, title);
            window.AddMessage(text);
            window.AddButton("OK", true, true);
            window.ShowDialog();
        }

        public static bool Confirm(DependencyObject owner, string title, string text, string accept, string cancel = "Cancel")
        {
            var window = new DialogWindow(owner, title);
            window.AddMessage(text);
            window.AddButton(accept, true, false);
            window.AddButton(cancel, false, true);
            return window.ShowDialog() == true;
        }

        /// <summary>Returns true to save, false to discard and null to stay.</summary>
        public static bool? AskSave(DependencyObject owner, string action)
        {
            bool? result = null;
            var window = new DialogWindow(owner, "Save your changes?");
            window.AddMessage($"There are unsaved changes. Do you want to save them before you {action}?");
            window.AddButton("Save", true, false, () => { result = true; window.DialogResult = true; });
            window.AddButton("Don't save", false, false, () => { result = false; window.DialogResult = true; });
            window.AddButton("Cancel", false, true);
            window.ShowDialog();
            return result;
        }
    }

    /// <summary>Asks for a single value.</summary>
    public static class InputDialog
    {
        public static string AskText(DependencyObject owner, string title, string text, string value, bool canBeEmpty = false)
        {
            var box = new TextBox { Text = value, Margin = new Thickness(0, 14, 0, 0), MinWidth = 320 };
            if (!Show(owner, title, text, box)) return null;
            string result = box.Text.Trim();
            return result.Length == 0 && !canBeEmpty ? null : result;
        }

        public static long? AskNumber(DependencyObject owner, string title, string text, long value, long minimum, long maximum, int hexDigits = 0)
        {
            var box = new NumberBox { HexDigits = hexDigits, Minimum = minimum, Maximum = maximum, Value = value, Margin = new Thickness(0, 14, 0, 0), MinWidth = 320 };
            if (!Show(owner, title, text, box)) return null;
            box.Accept();
            return box.Value;
        }

        private static bool Show(DependencyObject owner, string title, string text, TextBox box)
        {
            var window = new DialogWindow(owner, title);
            window.AddMessage(text);
            window.Add(box);
            window.AddButton("OK", true, false);
            window.AddButton("Cancel", false, true);
            window.ContentRendered += (s, e) =>
            {
                Keyboard.Focus(box);
                box.SelectAll();
            };
            // The number box keeps Enter to itself, but here it means OK.
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) window.DialogResult = true;
                if (e.Key == Key.Escape) window.DialogResult = false;
            };
            return window.ShowDialog() == true;
        }
    }
}
