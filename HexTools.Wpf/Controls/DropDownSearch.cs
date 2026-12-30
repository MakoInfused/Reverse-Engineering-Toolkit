using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HexTools.Wpf
{
    /// <summary>
    /// The content of a drop-down with a search box above its items. The items of the drop-down stay as they are, and what was found is shown in a list of its own.
    /// So a search never changes the selection. The hexadecimal number of an item always finds this one first, so the number and Enter are enough to choose it.
    /// Typing opens a closed drop-down. The style of the drop-downs contains it, and <see cref="IsSearchableProperty"/> turns it on.
    /// </summary>
    public sealed class DropDownSearch : Grid
    {
        /// <summary>Something which was found. Items of the drop-down can be elements, which cannot be in two places.</summary>
        private sealed class Match
        {
            public object Item { get; set; }
            public string Text { get; set; }
            public override string ToString() => Text;
        }

        /// <summary>Whether a drop-down has a search box. Without a value it follows <see cref="IsSearchableByDefault"/>.</summary>
        public static readonly DependencyProperty IsSearchableProperty = DependencyProperty.RegisterAttached("IsSearchable", typeof(bool?), typeof(DropDownSearch), new PropertyMetadata(null));
        public static bool? GetIsSearchable(DependencyObject o) => (bool?)o.GetValue(IsSearchableProperty);
        public static void SetIsSearchable(DependencyObject o, bool? value) => o.SetValue(IsSearchableProperty, value);

        /// <summary>For all drop-downs of the program which do not say it themselves.</summary>
        public static bool IsSearchableByDefault { get; set; }

        // The content is only created when the drop-down opens for the first time, so what is typed before has to wait.
        private static readonly DependencyProperty SearchProperty = DependencyProperty.RegisterAttached("Search", typeof(DropDownSearch), typeof(DropDownSearch), new PropertyMetadata(null));
        private static readonly DependencyProperty WaitingTextProperty = DependencyProperty.RegisterAttached("WaitingText", typeof(string), typeof(DropDownSearch), new PropertyMetadata(""));

        static DropDownSearch() => EventManager.RegisterClassHandler(typeof(ComboBox), PreviewTextInputEvent, new TextCompositionEventHandler((s, e) =>
        {
            if (!e.Handled && s is ComboBox owner && !((owner.GetValue(SearchProperty) as DropDownSearch)?._text.IsKeyboardFocused ?? false)) e.Handled = Type(owner, e.Text);
        }));

        private static bool IsOn(ComboBox owner) => !owner.IsEditable && !EditLink.GetIsFixed(owner) && (GetIsSearchable(owner) ?? IsSearchableByDefault);

        /// <summary>Types into the search of a drop-down and opens it. Returns false when it has none, or when this is no text.</summary>
        public static bool Type(ComboBox owner, string text)
        {
            if (!IsOn(owner) || !owner.IsEnabled || string.IsNullOrWhiteSpace(text) || text.Any(char.IsControl)) return false;
            if (owner.IsDropDownOpen && owner.GetValue(SearchProperty) is DropDownSearch search && search._box.IsVisible) search.Append(text);
            else
            {
                owner.SetValue(WaitingTextProperty, (string)owner.GetValue(WaitingTextProperty) + text);
                owner.IsDropDownOpen = true;
            }
            return true;
        }

        private readonly TextBox _text = new TextBox { Padding = new Thickness(15, 5, 7, 5), ToolTip = "Type a part of the name, or the number. Enter chooses the marked one, and the arrow keys mark another." };
        private readonly ListBox _matches = new ListBox { Visibility = Visibility.Collapsed, Focusable = false };
        private readonly TextBlock _nothing = new TextBlock { Text = "Nothing found", Margin = new Thickness(14, 8, 14, 10), Visibility = Visibility.Collapsed };
        private readonly Grid _box = new Grid { Margin = new Thickness(6, 4, 6, 6), Visibility = Visibility.Collapsed };
        private ComboBox _owner;

        public DropDownSearch()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            var icon = new System.Windows.Shapes.Path { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0), IsHitTestVisible = false };
            icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "Icon.Search");
            icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Hex.TextMuted");
            _nothing.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
            _box.Children.Add(_text);
            _box.Children.Add(icon);
            SetRow(_matches, 1);
            SetRow(_nothing, 1);
            Children.Add(_box);
            Children.Add(_matches);
            Children.Add(_nothing);

            Loaded += (s, e) => Attach(TemplatedParent as ComboBox);

            // The events of these would look like events of the drop-down to the page around it.
            _matches.SelectionChanged += (s, e) => e.Handled = true;
            _text.TextChanged += (s, e) =>
            {
                e.Handled = true;
                Find();
            };
            _text.PreviewKeyDown += OnKey;
            _matches.PreviewMouseLeftButtonDown += (s, e) =>
            {
                // Only the item: the list also has a scroll bar.
                if (!(ItemsControl.ContainerFromElement(_matches, e.OriginalSource as DependencyObject) is ListBoxItem item)) return;
                e.Handled = true;
                Choose(item.Content as Match);
            };
        }

        /// <summary>What is searched for. Every word has to be in the name.</summary>
        public string Text
        {
            get => _text.Text;
            set => _text.Text = value;
        }

        /// <summary>What the style put into it: the usual list of the drop-down.</summary>
        private IEnumerable<UIElement> Content => Children.Cast<UIElement>().Where(c => c != _box && c != _matches && c != _nothing);

        /// <summary>The names of what was found. Empty without a search.</summary>
        public IReadOnlyList<string> Matches => _matches.Items.Cast<Match>().Select(m => m.Text).ToList();

        private void Attach(ComboBox owner)
        {
            if (owner == null) return;
            if (_owner == null)
            {
                _owner = owner;
                foreach (var child in Content) SetRow(child, 1);
                owner.DropDownClosed += (s, e) => Clear();
                owner.SetValue(SearchProperty, this);
                owner.DropDownOpened += (s, e) => Open();
            }
            if (owner.IsDropDownOpen) Open();
        }

        private void Append(string text)
        {
            _text.Focus();
            _text.Text += text;
            _text.CaretIndex = _text.Text.Length;
        }

        private void Open()
        {
            bool isOn = IsOn(_owner);
            var waiting = (string)_owner.GetValue(WaitingTextProperty);
            _owner.SetValue(WaitingTextProperty, "");
            _box.Visibility = isOn ? Visibility.Visible : Visibility.Collapsed;
            if (!isOn) return;
            if (waiting != "") Append(waiting);
            // The drop-down gives the focus to its selected item first, which also scrolls to it.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (_owner.IsDropDownOpen) _text.Focus();
            }));
        }

        private void Clear()
        {
            _text.Text = "";
            MinWidth = 0;
        }

        private static string Describe(ComboBox owner, object item)
        {
            if (item is ContentControl control) return control.Content?.ToString() ?? "";
            string path = owner.DisplayMemberPath;
            return (string.IsNullOrEmpty(path) ? item : item?.GetType().GetProperty(path)?.GetValue(item))?.ToString() ?? "";
        }

        /// <summary>The number in front of a name such as "0B: Tien". -1 when there is none.</summary>
        private static long ReadNumber(string text) => text.IndexOf(':') is int end && end > 0 ? ParseNumber(text.Substring(0, end)) : -1;
        private static long ParseNumber(string text) => long.TryParse(text.Trim(), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out long number) ? number : -1;

        private void Find()
        {
            long number = ParseNumber(_text.Text);
            bool IsNumber(Match m) => number >= 0 && ReadNumber(m.Text) == number;
            var words = _text.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool isSearch = words.Length > 0 && _owner != null;
            // The window should not get smaller while somebody types.
            if (isSearch && MinWidth == 0) MinWidth = ActualWidth;
            var found = !isSearch ? new List<Match>() : _owner.Items.Cast<object>().Where(i => (i as UIElement)?.IsEnabled != false).Select(i => new Match { Item = i, Text = Describe(_owner, i) })
                .Where(m => IsNumber(m) || words.All(w => m.Text.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0))
                .OrderByDescending(IsNumber).ToList();
            _matches.ItemTemplate = _owner?.ItemTemplate == null ? null : CreateTemplate(_owner.ItemTemplate);
            _matches.ItemsSource = found;
            _matches.SelectedIndex = found.Count > 0 ? 0 : -1;
            if (found.Count > 0) _matches.ScrollIntoView(found[0]);
            _matches.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _nothing.Visibility = isSearch && found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var child in Content) child.Visibility = isSearch ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>Shows the item in the same way as the drop-down.</summary>
        private static DataTemplate CreateTemplate(DataTemplate template)
        {
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetBinding(ContentPresenter.ContentProperty, new System.Windows.Data.Binding(nameof(Match.Item)));
            content.SetValue(ContentPresenter.ContentTemplateProperty, template);
            return new DataTemplate { VisualTree = content };
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            const int page = 10;
            int step = e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : e.Key == Key.PageDown ? page : e.Key == Key.PageUp ? -page : 0;
            if (e.Key == Key.Escape && _text.Text != "")
            {
                _text.Text = "";
                e.Handled = true;
            }
            else if (_text.Text.Trim() == "")
            {
                // Without a search the drop-down does this itself, starting at the selected item.
                if (step != 0 && FindContainer() is ComboBoxItem item)
                {
                    item.Focus();
                    if (Math.Abs(step) == 1) item.MoveFocus(new TraversalRequest(step > 0 ? FocusNavigationDirection.Down : FocusNavigationDirection.Up));
                    e.Handled = true;
                }
            }
            else if (step != 0)
            {
                int count = _matches.Items.Count;
                if (count > 0)
                {
                    _matches.SelectedIndex = Math.Max(0, Math.Min(count - 1, _matches.SelectedIndex + step));
                    _matches.ScrollIntoView(_matches.SelectedItem);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                if (_matches.SelectedItem is Match match) Choose(match);
                e.Handled = true;
            }
        }

        private ComboBoxItem FindContainer()
        {
            var generator = _owner.ItemContainerGenerator;
            return generator.ContainerFromIndex(Math.Max(0, _owner.SelectedIndex)) as ComboBoxItem
                ?? Enumerable.Range(0, _owner.Items.Count).Select(i => generator.ContainerFromIndex(i) as ComboBoxItem).FirstOrDefault(i => i != null);
        }

        private void Choose(Match match)
        {
            if (match == null) return;
            var owner = _owner;
            // Before it closes, because a table ends its edit then.
            owner.SelectedItem = match.Item;
            owner.IsDropDownOpen = false;
            owner.Focus();
        }
    }
}
