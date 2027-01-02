using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>
    /// A message of the game, with a tab for the text and one which shows it the way the game does.
    /// The preview follows what is typed, before it is saved.
    /// </summary>
    public class HexMessageBox : TabControl
    {
        private readonly Image _image = new Image { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        private readonly TextBlock _label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        private readonly TextBlock _hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        private readonly Button _previous = new Button { Content = "Previous", ToolTip = "Shows the part of the text before this one" };
        private readonly Button _next = new Button { Content = "Next", ToolTip = "Shows the part of the text which comes after a button is pressed" };
        private IReadOnlyList<MessagePage> _pages = new MessagePage[0];
        private int _page;

        /// <summary>The tooltip of a tab itself would also be shown for everything on its page.</summary>
        private static TextBlock Title(string text, string toolTip) => new TextBlock { Text = text, ToolTip = toolTip };

        public HexMessageBox()
        {
            SetResourceReference(StyleProperty, typeof(TabControl));
            TextBox = new HexTextBox
            {
                LengthMode = TextLengthMode.Terminated,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MinHeight = 220,
                MaxHeight = 460,
                MaxWidth = 640,
                MinWidth = 420,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);
            _hint.SetResourceReference(StyleProperty, "Hex.Hint");
            _previous.Click += (s, e) => ShowPage(_page - 1);
            _next.Click += (s, e) => ShowPage(_page + 1);

            var pages = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Children = { _previous, _label, _next } };
            // As wide as there is room, but never wider than this. The search box should not move while the list gets shorter.
            var symbols = new Grid { ColumnDefinitions = { new ColumnDefinition { MaxWidth = 640 } }, Children = { Symbols } };
            Items.Add(new TabItem { Header = Title("Text", "The text with its codes, to change it"), Content = new StackPanel { Children = { TextBox, symbols } } });
            Items.Add(new TabItem { Header = Title("Preview", "The text in the window of the game"), Content = new StackPanel { Children = { _image, pages, _hint } } });
            // Texts are read more often than changed.
            SelectedIndex = 1;

            Symbols.Source = () => Renderer == null || !RomDocument.Current.IsOpen ? new MessageSymbol[0]
                // The code for the end of the text cannot be inside of it.
                : Renderer.GetSymbols(RomDocument.Current, Table).Where(symbol => ((TextField)TextBox.Field).CanContain(symbol.Text)).ToList();
            Symbols.Inserted += (s, symbol) => Insert(symbol.Text);
            TextBox.IsEnabledChanged += (s, e) => Symbols.IsEnabled = TextBox.IsEnabled;
            Symbols.IsEnabled = TextBox.IsEnabled;
            // These live as long as the program, like the page.
            RomDocument.Current.Reset += (s, e) => Symbols.Invalidate(true);
            RomDocument.Current.Changed += (s, e) => Symbols.Invalidate(false);
            Table = TextTable.Current;

            TextBox.TextChanged += (s, e) => ShowPreview();
            TextBox.Field.Loaded += (s, e) =>
            {
                _page = 0;
                ShowPreview();
            };
        }

        public HexTextBox TextBox { get; }

        /// <summary>The codes of the text. Some windows of a game can have other ones than the rest.</summary>
        public TextTable Table
        {
            get => ((TextField)TextBox.Field).Table;
            set
            {
                Table.Changed -= ForgetSymbols;
                ((TextField)TextBox.Field).Table = value;
                value.Changed += ForgetSymbols;
                Symbols.Invalidate(true);
            }
        }

        private void ForgetSymbols(object sender, EventArgs e) => Symbols.Invalidate(true);

        /// <summary>The buttons below the text.</summary>
        public SymbolPanel Symbols { get; } = new SymbolPanel();

        /// <summary>Puts text in the place of the selection, and the cursor behind it.</summary>
        public void Insert(string text)
        {
            if (!TextBox.IsEnabled) return;
            text = text.Replace(TextField.LineBreakSymbol, Environment.NewLine);
            int start = TextBox.SelectionStart;
            TextBox.SelectedText = text;
            TextBox.Select(start + text.Length, 0);
            TextBox.Focus();
        }

        /// <summary>Knows the codes and graphics of the game.</summary>
        public MessageRenderer Renderer { get; set; }

        /// <summary>Screen pixels per pixel of the console.</summary>
        public double Zoom { get; set; } = 2;

        /// <summary>Shown below the preview.</summary>
        public string Remark { get; set; }

        protected override void OnSelectionChanged(SelectionChangedEventArgs e)
        {
            base.OnSelectionChanged(e);
            if (e.OriginalSource == this) ShowPreview();
        }

        private void ShowPreview()
        {
            if (SelectedIndex != 1 || Renderer == null || !RomDocument.Current.IsOpen) return;
            var field = (TextField)TextBox.Field;
            var bytes = field.IsAvailable ? field.PreviewStored(TextBox.Text) : null;
            _pages = bytes == null ? new MessagePage[0] : Renderer.Parse(bytes);
            ShowPage(_page);
        }

        private void ShowPage(int page)
        {
            _page = Math.Max(0, Math.Min(page, _pages.Count - 1));
            _previous.IsEnabled = _page > 0;
            _next.IsEnabled = _page < _pages.Count - 1;
            _label.Text = _pages.Count == 0 ? "" : $"Window {_page + 1} of {_pages.Count}";
            _image.Source = null;
            if (_pages.Count == 0)
            {
                _hint.Text = TextBox.Problem ?? "There is nothing to show.";
                return;
            }

            var shown = _pages[_page];
            var notes = new List<string>(shown.Notes);
            if (TextBox.Problem != null) notes.Add(TextBox.Problem);
            if (!string.IsNullOrEmpty(Remark)) notes.Add(Remark);
            _hint.Text = string.Join("\n", notes);
            try
            {
                var picture = Renderer.Render(RomDocument.Current, shown);
                _image.Source = ImageFile.ToBitmap(picture);
                _image.Width = picture.Width * Zoom;
                _image.Height = picture.Height * Zoom;
            }
            catch (RomRangeException ex)
            {
                _hint.Text = "The graphics for the preview could not be read. " + ex.Message;
            }
        }
    }
}
