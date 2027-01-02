using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>
    /// Shows a whole ROM as rows of colors, or a part of it. The tooltip describes what is under the mouse, a click selects it,
    /// and the arrow keys go to the one before and after.
    /// </summary>
    public class StorageGraph : FrameworkElement
    {
        private const double Gutter = 54, Gap = 1;
        private readonly ToolTip _toolTip = new ToolTip { Placement = PlacementMode.Relative };
        private readonly TextBlock _description = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
        private IReadOnlyList<StorageRegion> _regions = new StorageRegion[0];
        private StorageRegion _selected;
        private Func<StorageRegion, bool> _isShown;
        private int _start, _length, _rowLength = 0x8000;

        public StorageGraph()
        {
            Focusable = true;
            SnapsToDevicePixels = true;
            _toolTip.PlacementTarget = this;
            _toolTip.Content = _description;
        }

        /// <summary>The colors of the regions.</summary>
        public Func<StorageRegion, Brush> BrushOf { get; set; } = r => Brushes.Gray;

        /// <summary>The text of the tooltip.</summary>
        public Func<StorageRegion, string> Describe { get; set; } = r => r.Name;

        /// <summary>The text in front of a row.</summary>
        public Func<int, string> NameRow { get; set; } = address => address.ToString("X6");

        /// <summary>Raised when the user selects something. The number is the exact address.</summary>
        public event EventHandler<int> Picked;

        public IReadOnlyList<StorageRegion> Regions => _regions;

        /// <param name="start">The first address which is shown.</param>
        /// <param name="rowLength">Bytes in a row.</param>
        public void Show(IReadOnlyList<StorageRegion> regions, int start, int length, int rowLength)
        {
            _regions = regions;
            _start = start;
            _length = length;
            _rowLength = rowLength;
            _toolTip.IsOpen = false;
            InvalidateVisual();
        }

        public StorageRegion Selected
        {
            get => _selected;
            set
            {
                _selected = value;
                InvalidateVisual();
            }
        }

        /// <summary>Everything else gets pale. Null shows all of them.</summary>
        public Func<StorageRegion, bool> Highlight
        {
            get => _isShown;
            set
            {
                _isShown = value;
                InvalidateVisual();
            }
        }

        private int Rows => Math.Max(1, (_length + _rowLength - 1) / _rowLength);
        private double RowHeight => Math.Min(40, ActualHeight / Rows);
        private double RowWidth => Math.Max(1, ActualWidth - Gutter);

        protected override void OnRender(DrawingContext context)
        {
            // Without a background, the gaps would not notice the mouse.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            if (_length == 0 || _regions.Count == 0) return;
            double height = RowHeight, bar = height > 4 ? height - Gap : height;
            var text = TryFindResource("Hex.TextMuted") as Brush ?? Brushes.Gray;
            // Not every row has room for its name.
            int step = 1;
            while (height * step < 13) step *= 2;
            for (int row = 0; row < Rows; row += step)
            {
                var name = new FormattedText(NameRow(_start + row * _rowLength), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), 10.5, text, 1);
                context.DrawText(name, new Point(0, row * height + Math.Max(0, (Math.Min(height, 16) - name.Height) / 2)));
            }

            int first = Math.Max(0, StorageMap.Find(_regions, _start));
            for (int i = first; i < _regions.Count && _regions[i].Address < _start + _length; i++)
            {
                bool isPale = _isShown != null && !_isShown(_regions[i]);
                if (isPale) context.PushOpacity(0.18);
                foreach (var part in FindParts(_regions[i], height, bar)) context.DrawRectangle(BrushOf(_regions[i]), null, part);
                if (isPale) context.Pop();
            }
            if (_selected == null) return;
            var pen = new Pen(TryFindResource("Hex.Text") as Brush ?? Brushes.White, 2);
            foreach (var part in FindParts(_selected, height, bar))
                context.DrawRectangle(null, pen, new Rect(part.X - 1, part.Y - 1, part.Width + 2, part.Height + 2));
        }

        /// <summary>A region can go over several rows.</summary>
        private IEnumerable<Rect> FindParts(StorageRegion region, double height, double bar)
        {
            int start = Math.Max(region.Address, _start) - _start, end = Math.Min(region.End, _start + _length) - _start;
            while (start < end)
            {
                int row = start / _rowLength, stop = Math.Min(end, (row + 1) * _rowLength);
                double left = Gutter + (start - row * _rowLength) * RowWidth / _rowLength, right = Gutter + (stop - row * _rowLength) * RowWidth / _rowLength;
                yield return new Rect(left, row * height, Math.Max(1, right - left), bar);
                start = stop;
            }
        }

        /// <returns>The address at a place, or -1.</returns>
        public int FindAddress(Point point)
        {
            if (_length == 0 || point.X < Gutter || point.Y < 0 || point.Y >= RowHeight * Rows) return -1;
            int address = _start + (int)(point.Y / RowHeight) * _rowLength + Math.Min(_rowLength - 1, (int)((point.X - Gutter) * _rowLength / RowWidth));
            return address < _start + _length ? address : -1;
        }

        private StorageRegion FindRegion(int address)
        {
            int index = address < 0 ? -1 : StorageMap.Find(_regions, address);
            return index < 0 ? null : _regions[index];
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var point = e.GetPosition(this);
            var region = FindRegion(FindAddress(point));
            if (region == null)
            {
                _toolTip.IsOpen = false;
                return;
            }
            _description.Text = Describe(region);
            _toolTip.HorizontalOffset = point.X + 16;
            _toolTip.VerticalOffset = point.Y + 20;
            _toolTip.IsOpen = true;
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            _toolTip.IsOpen = false;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            Pick(FindAddress(e.GetPosition(this)));
        }

        public void Pick(int address)
        {
            if (!(FindRegion(address) is StorageRegion region)) return;
            Selected = region;
            Picked?.Invoke(this, address);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int step = e.Key == Key.Left || e.Key == Key.Up ? -1 : e.Key == Key.Right || e.Key == Key.Down ? 1 : 0;
            if (step == 0 || _selected == null) return;
            int next = StorageMap.Find(_regions, _selected.Address) + step;
            if (next >= 0 && next < _regions.Count) Pick(_regions[next].Address);
            e.Handled = true;
        }
    }
}
