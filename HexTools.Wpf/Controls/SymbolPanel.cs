using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>Buttons for everything which is hard to type, with a box to search them.</summary>
    public sealed class SymbolPanel : DockPanel
    {
        private readonly TextBox _search = new TextBox { Padding = new Thickness(28, 5, 7, 5), ToolTip = "Search by name. Enter inserts the first one." };
        private readonly StackPanel _groups = new StackPanel();
        private readonly TextBlock _nothing = new TextBlock { Text = "Nothing found.", Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        private readonly List<Entry> _entries = new List<Entry>();
        private bool _outdated = true;

        private sealed class Entry
        {
            public MessageSymbol Symbol;
            public Button Button;
            public UIElement Group;
        }

        public SymbolPanel()
        {
            var icon = new Path { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0), IsHitTestVisible = false };
            icon.SetResourceReference(Path.DataProperty, "Icon.Search");
            icon.SetResourceReference(Shape.FillProperty, "Hex.TextMuted");
            var label = new TextBlock { Text = "Insert", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            label.SetResourceReference(StyleProperty, "Hex.Label");
            SetDock(label, Dock.Left);
            var top = new DockPanel { Margin = new Thickness(0, 12, 0, 4), Children = { label, new Grid { Children = { _search, icon } } } };
            SetDock(top, Dock.Top);
            Children.Add(top);
            _nothing.SetResourceReference(StyleProperty, "Hex.Hint");
            Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 300, Focusable = false, Content = new StackPanel { Children = { _nothing, _groups } } });

            _search.TextChanged += (s, e) => Filter();
            _search.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    var first = _entries.FirstOrDefault(x => x.Button.Visibility == Visibility.Visible);
                    if (first != null) Inserted?.Invoke(this, first.Symbol);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape && _search.Text.Length > 0)
                {
                    _search.Clear();
                    e.Handled = true;
                }
            };
            IsVisibleChanged += (s, e) => Fill();
        }

        /// <summary>Returns what can be inserted.</summary>
        public Func<IReadOnlyList<MessageSymbol>> Source { get; set; }

        /// <summary>Raised when the user picks a symbol.</summary>
        public event EventHandler<MessageSymbol> Inserted;

        public TextBox SearchBox => _search;

        /// <summary>The symbols which match the search.</summary>
        public IEnumerable<MessageSymbol> Shown => _entries.Where(e => e.Button.Visibility == Visibility.Visible).Select(e => e.Symbol);

        /// <summary>Reads the symbols again the next time they are looked at, or at once when nobody would notice.</summary>
        public void Invalidate(bool now)
        {
            _outdated = true;
            if (now) Fill();
        }

        private void Fill()
        {
            if (!_outdated || !IsVisible || Source == null) return;
            _outdated = false;
            _groups.Children.Clear();
            _entries.Clear();
            foreach (var group in Source().GroupBy(s => s.Group))
            {
                var heading = new TextBlock { Text = group.Key, Margin = new Thickness(0, 8, 0, 6) };
                heading.SetResourceReference(StyleProperty, "Hex.Label");
                var buttons = new WrapPanel();
                var panel = new StackPanel { Children = { heading, buttons } };
                _groups.Children.Add(panel);
                foreach (var symbol in group)
                {
                    var button = CreateButton(symbol);
                    buttons.Children.Add(button);
                    _entries.Add(new Entry { Symbol = symbol, Button = button, Group = panel });
                }
            }
            Filter();
        }

        private Button CreateButton(MessageSymbol symbol)
        {
            ColorImage picture = null;
            // The buttons work without pictures, for example when an address is wrong for this ROM.
            try { picture = symbol.Picture?.Invoke(); }
            catch (RomRangeException) { }

            var name = new TextBlock { Text = symbol.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var content = new StackPanel();
            bool large = picture != null && picture.Height > 16;
            if (picture != null)
            {
                var image = new Image { Source = ImageFile.ToBitmap(picture), Width = picture.Width * (large ? 1.5 : 2), Height = picture.Height * (large ? 1.5 : 2), Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                content.Children.Add(image);
                content.Orientation = large ? Orientation.Vertical : Orientation.Horizontal;
                name.Margin = large ? new Thickness(0, 4, 0, 0) : new Thickness(6, 0, 0, 0);
                name.HorizontalAlignment = HorizontalAlignment.Center;
            }
            content.Children.Add(name);

            string size = symbol.Length == 1 ? "1 byte" : symbol.Length + " bytes";
            var button = new Button
            {
                Content = content,
                Padding = large ? new Thickness(4, 6, 4, 6) : new Thickness(8, 3, 8, 3),
                Width = large ? 84 : double.NaN,
                Margin = new Thickness(0, 0, 6, 6),
                // The text box keeps the focus, and with it the place to insert at.
                Focusable = false,
                ToolTip = $"{symbol.Name} ({size})" + (symbol.Description == null ? "" : "\n" + symbol.Description)
            };
            button.Click += (s, e) => Inserted?.Invoke(this, symbol);
            return button;
        }

        private void Filter()
        {
            var words = _search.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var entry in _entries)
            {
                // A group is found as well, which shows everything in it.
                string text = $"{entry.Symbol.Name} {entry.Symbol.Group} {entry.Symbol.Text}";
                bool found = words.All(w => text.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0);
                entry.Button.Visibility = found ? Visibility.Visible : Visibility.Collapsed;
            }
            foreach (var group in _entries.GroupBy(e => e.Group))
                group.Key.Visibility = group.Any(e => e.Button.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
            _nothing.Visibility = _entries.Any(e => e.Button.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
