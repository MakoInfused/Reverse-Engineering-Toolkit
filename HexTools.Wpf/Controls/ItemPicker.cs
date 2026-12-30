using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HexTools.Wpf
{
    /// <summary>A number which can be chosen, and what it stands for.</summary>
    public sealed class PickerItem
    {
        public long Number { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }

        /// <summary>Draws a picture of it when it is needed. May be null.</summary>
        public Func<ImageSource> Picture { get; set; }
    }

    /// <summary>What can be chosen in an <see cref="ItemPicker"/>.</summary>
    public sealed class PickerList
    {
        public IReadOnlyList<PickerItem> Items { get; set; } = new PickerItem[0];

        /// <summary>The names of different versions of the list, for example one for every character. Without them there is only one.</summary>
        public IReadOnlyList<string> Views { get; set; } = new string[0];
        public string ViewTitle { get; set; }

        /// <summary>The version which these items belong to.</summary>
        public int View { get; set; }
        public bool HasPictures => Items.Any(i => i.Picture != null);
    }

    /// <summary>
    /// Pictures for the items of the lists in the <see cref="HexTools.Core.DefinitionCatalog"/>. Only the program knows them, so it has to set <see cref="Find"/>.
    /// Drop-downs whose items have pictures get a button which opens the <see cref="ItemPicker"/>.
    /// </summary>
    public static class ItemPictures
    {
        /// <summary>Gets the name of a list, and returns what draws an item by its number there. Null when the list has no pictures.</summary>
        public static Func<string, Func<int, ImageSource>> Find { get; set; } = list => null;

        /// <summary>Raised when pictures have to be drawn again.</summary>
        public static event EventHandler Changed;
        public static void Update() => Changed?.Invoke(null, EventArgs.Empty);

        internal static ImageSource Draw(ChoiceItem item) => item?.List == null ? null : Find(item.List)?.Invoke(item.Index);

        /// <summary>The choices of a drop-down for the <see cref="ItemPicker"/>.</summary>
        public static PickerList CreateList(IEnumerable<ChoiceItem> items) => new PickerList
        {
            Items = items.Select(i => new PickerItem { Number = i.Key, Name = i.Name, Picture = i.List != null && Find(i.List) != null ? () => Draw(i) : (Func<ImageSource>)null }).ToList()
        };
    }

    /// <summary>Shows the picture of what is selected in a <see cref="ChoiceBox"/>.</summary>
    public sealed class ItemPicture : Border
    {
        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ChoiceBox), typeof(ItemPicture), new PropertyMetadata(null, (d, e) => ((ItemPicture)d).Attach(e.OldValue as ChoiceBox)));
        private ChoiceItem _shown;

        /// <summary>Draws the selected item in another way than the lists do, for example when more fields decide how it looks. Call <see cref="Refresh"/> when these change.</summary>
        public Func<ChoiceItem, ImageSource> DrawItem { get; set; }

        /// <summary>Shows small pictures larger, with sharp pixels.</summary>
        public int Zoom { get; set; } = 1;

        /// <summary>Draws the picture again.</summary>
        public void Refresh()
        {
            _shown = null;
            Draw();
        }

        public ItemPicture()
        {
            Loaded += (s, e) =>
            {
                ItemPictures.Changed -= OnChanged;
                ItemPictures.Changed += OnChanged;
                Draw();
            };
            Unloaded += (s, e) => ItemPictures.Changed -= OnChanged;
        }

        public ChoiceBox Source
        {
            get => (ChoiceBox)GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        private void Attach(ChoiceBox old)
        {
            if (old != null) old.SelectionChanged -= OnSelectionChanged;
            if (Source != null) Source.SelectionChanged += OnSelectionChanged;
            Draw();
        }

        private void OnChanged(object sender, EventArgs e) => Refresh();
        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => Draw();

        private void Draw()
        {
            var item = Source?.SelectedItem as ChoiceItem;
            if (item != null && _shown != null && item.List == _shown.List && item.Index == _shown.Index) return;
            _shown = item;
            Child = IsLoaded && (DrawItem == null ? ItemPictures.Draw(item) : item == null ? null : DrawItem(item)) is ImageSource picture ? Create(picture) : null;
            if (!IsLoaded) _shown = null;
        }

        private FrameworkElement Create(ImageSource picture)
        {
            // Only as large as there is room.
            int zoom = (int)Math.Min(Zoom, Math.Min(Width / picture.Width, Height / picture.Height));
            if (zoom < 1 || Zoom <= 1) return ItemPicker.CreatePicture(picture, Math.Min(Width, Height));
            var image = new Image { Source = picture, Stretch = Stretch.Fill, Width = picture.Width * zoom, Height = picture.Height * zoom, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            return image;
        }
    }

    /// <summary>A window to choose from a list, with a search, descriptions and pictures.</summary>
    public static class ItemPicker
    {
        /// <summary>Opens the window for a <see cref="ChoiceBox"/>.</summary>
        public static readonly RoutedUICommand Command = new RoutedUICommand("Choose…", "Choose", typeof(ItemPicker), new InputGestureCollection { new KeyGesture(Key.F4, ModifierKeys.Control) });

        /// <summary>Shows the button in the template of a drop-down.</summary>
        public static readonly DependencyProperty IsShownProperty = DependencyProperty.RegisterAttached("IsShown", typeof(bool), typeof(ItemPicker), new PropertyMetadata(false));
        public static bool GetIsShown(DependencyObject element) => (bool)element.GetValue(IsShownProperty);
        public static void SetIsShown(DependencyObject element, bool value) => element.SetValue(IsShownProperty, value);

        private const double PictureSize = 84;

        /// <param name="load">Gets the number of a view, or -1 for the usual one.</param>
        /// <param name="findUsers">Returns what uses a number. Null when that is not known.</param>
        /// <param name="leave">Gets what to do when the user wants to go to one of them. The window is closed then.</param>
        /// <returns>Null when the user cancels.</returns>
        public static long? Ask(DependencyObject owner, string title, Func<int, PickerList> load, long current, Func<long, string> format, Func<long, IReadOnlyList<Reference>> findUsers = null, Action<Action> leave = null)
        {
            var values = load(-1);
            bool hasPictures = values.HasPictures;
            var window = new DialogWindow(owner, title) { MaxWidth = 860 };
            var list = new ListBox { Height = 400, Width = 760 };
            var users = new Dictionary<long, IReadOnlyList<Reference>>();
            var filter = new TextBox { MinWidth = 220, ToolTip = findUsers == null ? "Search by name, description or number" : "Search by name, description, number or what uses it" };
            var bar = new DockPanel { Margin = new Thickness(0, 14, 0, 10), Width = 760 };
            if (values.Views.Count > 1)
            {
                var view = new ChoiceBox { ItemsSource = values.Views, SelectedIndex = values.View, Width = 230, AllowEditLink = false };
                view.SelectionChanged += (s, e) =>
                {
                    values = load(view.SelectedIndex);
                    Fill(Selected()?.Number ?? current);
                };
                var label = new TextBlock { Text = values.ViewTitle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 8, 0) };
                DockPanel.SetDock(view, Dock.Right);
                DockPanel.SetDock(label, Dock.Right);
                bar.Children.Add(view);
                bar.Children.Add(label);
            }
            bar.Children.Add(filter);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            if (hasPictures) list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Height = 34, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            hint.SetResourceReference(FrameworkElement.StyleProperty, "Hex.Hint");
            var place = new Border { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, 0, 0, 0) };
            var button = window.AddButton("Choose", true, false);
            window.AddButton("Cancel", false, true);
            IReadOnlyList<Reference> UsersOf(long number) => users.TryGetValue(number, out var known) ? known : users[number] = findUsers?.Invoke(number) ?? new Reference[0];

            PickerItem Selected() => (list.SelectedItem as ListBoxItem)?.Tag as PickerItem;
            void Fill(long wanted)
            {
                string text = filter.Text.Trim();
                list.Items.Clear();
                foreach (var item in values.Items.Where(i => text.Length == 0
                    || $"{format(i.Number)} {i.Name} {i.Description} {(hasPictures ? "" : string.Join(" ", UsersOf(i.Number).Select(u => u.Name)))}".IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0))
                    list.Items.Add(new ListBoxItem { Tag = item, Content = hasPictures ? CreateTile(item, format) : CreateRow(item, format, findUsers == null ? (int?)null : UsersOf(item.Number).Count), HorizontalContentAlignment = HorizontalAlignment.Stretch });
                list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((PickerItem)i.Tag).Number == wanted) ?? list.Items.OfType<ListBoxItem>().FirstOrDefault();
                if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            }
            list.SelectionChanged += (s, e) =>
            {
                var item = Selected();
                button.IsEnabled = item != null;
                place.Child = null;
                hint.Text = item == null ? NothingFound : hasPictures ? item.Description : "";
                if (item == null || findUsers == null) return;
                if (UsersOf(item.Number).Count == 0) hint.Text = $"{hint.Text} Nothing uses it.".Trim();
                else place.Child = ReferenceList.CreateLink($"These use {(string.IsNullOrEmpty(item.Name) ? format(item.Number) : $"“{item.Name}”")}. Click one to go there.", UsersOf(item.Number), action =>
                {
                    leave(action);
                    window.DialogResult = false;
                });
            };
            list.MouseDoubleClick += (s, e) => { if (Selected() != null && FindItem(e.OriginalSource as DependencyObject)) window.DialogResult = true; };
            filter.TextChanged += (s, e) => Fill(Selected()?.Number ?? current);
            filter.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Down && e.Key != Key.Up || list.Items.Count == 0) return;
                list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (e.Key == Key.Down ? 1 : -1)));
                list.ScrollIntoView(list.SelectedItem);
                e.Handled = true;
            };
            window.Add(bar);
            window.Add(list);
            DockPanel.SetDock(place, Dock.Right);
            window.Add(new DockPanel { Width = 760, Margin = new Thickness(0, 10, 0, 0), Children = { place, hint } });
            window.ContentRendered += (s, e) =>
            {
                Keyboard.Focus(filter);
                if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            };
            Fill(current);
            return window.ShowDialog() == true ? Selected()?.Number : null;
        }

        private const string NothingFound = "Nothing was found.";

        private static bool FindItem(DependencyObject element)
        {
            while (element != null && !(element is ListBoxItem)) element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            return element != null;
        }

        private static TextBlock Muted(string text)
        {
            var block = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
            return block;
        }

        private const double SmallPicture = 24;

        /// <summary>A picture in its own size, or smaller when it does not fit.</summary>
        public static FrameworkElement CreatePicture(ImageSource source, double size)
        {
            // Symbols would be too small to recognize.
            double largest = Math.Max(source.Width, source.Height);
            int zoom = largest <= SmallPicture ? Math.Max(1, (int)(size / largest)) : 1;
            var image = zoom > 1
                ? new Image { Source = source, Stretch = Stretch.Fill, Width = source.Width * zoom, Height = source.Height * zoom, SnapsToDevicePixels = true }
                : new Image { Source = source, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Width = size, Height = size, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(image, zoom > 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            return image;
        }

        private static FrameworkElement CreateTile(PickerItem item, Func<long, string> format)
        {
            var panel = new StackPanel { Width = 104, Margin = new Thickness(0, 4, 0, 4) };
            var place = new Border { Height = PictureSize };
            panel.Children.Add(place);
            // Drawing takes a moment when there are many, so the window opens first.
            place.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (item.Picture?.Invoke() is ImageSource source) place.Child = CreatePicture(source, PictureSize);
                else
                {
                    var missing = Muted("No picture");
                    missing.VerticalAlignment = VerticalAlignment.Center;
                    missing.HorizontalAlignment = HorizontalAlignment.Center;
                    place.Child = missing;
                }
            }), DispatcherPriority.Background);
            var number = Muted(format(item.Number));
            number.TextAlignment = TextAlignment.Center;
            panel.Children.Add(number);
            panel.Children.Add(new TextBlock { Text = item.Name, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 12, Height = 32, TextTrimming = TextTrimming.CharacterEllipsis });
            return panel;
        }

        private static FrameworkElement CreateRow(PickerItem item, Func<long, string> format, int? users)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var number = Muted(format(item.Number));
            number.Width = 44;
            number.Margin = new Thickness(0, 1, 0, 0);
            row.Children.Add(number);
            if (users != null) row.Children.Add(CreateCount(users.Value));
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = item.Name, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(item.Description)) text.Children.Add(Muted(item.Description));
            row.Children.Add(text);
            return row;
        }

        private static FrameworkElement CreateCount(int users)
        {
            var used = Muted(users == 0 ? "Not used" : users == 1 ? "1 use" : string.Format(CultureInfo.CurrentCulture, "{0} uses", users));
            used.Width = 72;
            used.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(used, Dock.Right);
            return used;
        }
    }
}
