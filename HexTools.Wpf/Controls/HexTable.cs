using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>A column of a <see cref="HexTable"/>, see <see cref="TableColumn"/>.</summary>
    public sealed class HexTableColumn
    {
        public string Header { get; set; } = "";

        /// <summary>Explains the column. Shown for its header.</summary>
        public string ToolTip { get; set; }
        public DataGridLength Width { get; set; } = DataGridLength.Auto;
        [TypeConverter(typeof(HexIntConverter))] public int Offset { get; set; }
        public int Length { get; set; } = 1;
        public long Maximum { get; set; } = long.MaxValue;

        /// <summary>See <see cref="TableColumn.Unit"/>.</summary>
        public int Unit { get; set; } = 1;
        public bool IsRunningTotal { get; set; }
        public bool LastRowIsTotal { get; set; }

        /// <summary>See <see cref="TableColumn.FindHighByte"/>. Set this before the table is shown.</summary>
        public Func<int, int, int?> FindHighByte { get; set; }

        /// <summary>Shows hexadecimal numbers.</summary>
        public bool IsHex { get; set; }

        /// <summary>Shows a drop-down with the items of these lists.</summary>
        public string ItemSource { get; set; }

        /// <summary>The number for "None", or empty.</summary>
        public string NullKey { get; set; }
    }

    /// <summary>Something to know about a row of a <see cref="HexTable"/>, shown behind its values.</summary>
    public sealed class HexRowNote
    {
        public string Text { get; set; }

        /// <summary>The row cannot be changed until the user unlocks it with a button.</summary>
        public bool IsLocked { get; set; }

        /// <summary>
        /// Goes to where the values of the row are edited. The button for editing next to a choice does this when there is nothing to edit for the choice itself.
        /// </summary>
        public Action OpenLink { get; set; }
        public string LinkHint { get; set; }

        /// <summary>The tooltip of that button. It should say what the user has to know before.</summary>
        public string UnlockHint { get; set; }
    }

    public sealed class HexTableEditEventArgs : CancelEventArgs
    {
        internal HexTableEditEventArgs(int row, int column, long value)
        {
            Row = row;
            Column = column;
            Value = value;
        }

        public int Row { get; }
        public int Column { get; }
        public long Value { get; }
    }

    /// <summary>What a row of a <see cref="HexTable"/> binds to.</summary>
    public sealed class HexTableRow
    {
        private readonly HexTable _table;
        private readonly TableRow _row;

        internal HexTableRow(HexTable table, TableRow row)
        {
            _table = table;
            _row = row;
        }

        public int Number => _row.Number;
        public HexRowNote Note { get; internal set; }
        public string NoteText => Note?.Text;
        public Visibility LockVisibility => Note?.IsLocked == true ? Visibility.Visible : Visibility.Collapsed;
        public string UnlockHint => Note?.UnlockHint;
        public double ValueOpacity => Note?.IsLocked == true ? 0.45 : 1;
        internal int Index => _row.Index;
        public string this[int column] => _table.FormatCell(_row, column);
        public object GetKey(int column) => _row[column];
    }

    /// <summary>A table of ROM data. Double click or F2 edits a cell.</summary>
    public class HexTable : DataGrid, IFieldControl
    {
        private readonly TableField _field = new TableField();
        private readonly List<List<ChoiceItem>> _choices = new List<List<ChoiceItem>>();
        private bool _built;

        public HexTable()
        {
            AutoGenerateColumns = false;
            CanUserAddRows = false;
            CanUserDeleteRows = false;
            CanUserReorderColumns = false;
            CanUserSortColumns = false;
            CanUserResizeRows = false;
            SelectionUnit = DataGridSelectionUnit.CellOrRowHeader;
            SelectionMode = DataGridSelectionMode.Single;
            HeadersVisibility = DataGridHeadersVisibility.Column;
            EnableRowVirtualization = true;
            _field.Loaded += (s, e) => ShowField(true);
        }

        public RomField Field
        {
            get
            {
                Build();
                return _field;
            }
        }

        public TableField Table => _field;

        [TypeConverter(typeof(HexIntConverter))]
        public int Offset
        {
            get => _field.Offset;
            set => _field.Offset = value;
        }

        /// <summary>Bytes per row.</summary>
        public int RowLength
        {
            get => _field.RowLength;
            set => _field.RowLength = value;
        }

        public bool UsesRecordOffset
        {
            get => _field.UsesRecordOffset;
            set => _field.UsesRecordOffset = value;
        }

        public CountMode CountMode
        {
            get => _field.CountMode;
            set => _field.CountMode = value;
        }

        [TypeConverter(typeof(HexIntConverter))]
        public int Count
        {
            get => _field.Count;
            set => _field.Count = value;
        }

        /// <summary>The number of the first row.</summary>
        public int FirstNumber
        {
            get => _field.FirstNumber;
            set => _field.FirstNumber = value;
        }

        /// <summary>Title of the column with the row numbers, or empty to hide it.</summary>
        public string NumberHeader { get; set; } = "";

        /// <summary>The tooltip of that column.</summary>
        public string NumberHint { get; set; }

        public Collection<HexTableColumn> Fields { get; } = new Collection<HexTableColumn>();

        /// <summary>Set to false to block edits without disabling scrolling.</summary>
        public bool AllowEdit
        {
            get => !IsReadOnly;
            set => IsReadOnly = !value;
        }

        /// <summary>Set this before the table is shown to have a column with notes. Gets the index of a row.</summary>
        public Func<int, HexRowNote> DescribeRow { get; set; }

        /// <summary>Raised when the user unlocks a row, with its index. <see cref="DescribeRow"/> is asked again afterwards.</summary>
        public event Action<int> Unlocked;

        /// <summary>Raised before a value of the user is written, which can still be cancelled.</summary>
        public event EventHandler<HexTableEditEventArgs> Entering;

        protected override void OnBeginningEdit(DataGridBeginningEditEventArgs e)
        {
            if (e.Row.Item is HexTableRow row && row.Note?.IsLocked == true) e.Cancel = true;
            base.OnBeginningEdit(e);
        }

        internal string FormatCell(TableRow row, int column)
        {
            var field = Fields[column];
            if (_choices[column] != null)
                return (_choices[column].FirstOrDefault(c => c.Key == row[column]) ?? new ChoiceItem(row[column], "(not in the list)", field.Length * 2)).ToString();
            return FormatNumber(row[column], field);
        }

        private static string FormatNumber(long value, HexTableColumn field) => field.IsHex
            ? value.ToString("X" + field.Length * 2, CultureInfo.InvariantCulture)
            : value.ToString("N0", CultureInfo.CurrentCulture);

        private Style CreateHeaderStyle(string hint)
        {
            if (string.IsNullOrEmpty(hint)) return null;
            var style = new Style(typeof(DataGridColumnHeader), TryFindResource("Hex.ColumnHeader") as Style);
            style.Setters.Add(new Setter(ToolTipProperty, hint));
            return style;
        }

        private void Build()
        {
            if (_built && _choices.Count == Fields.Count && Columns.OfType<NoteColumn>().Any() == (DescribeRow != null)) return;
            _built = true;
            Columns.Clear();
            _field.Columns.Clear();
            _choices.Clear();
            if (NumberHeader.Length > 0)
                Columns.Add(new DataGridTextColumn { Header = NumberHeader, HeaderStyle = CreateHeaderStyle(NumberHint), Binding = new Binding(nameof(HexTableRow.Number)) { Mode = BindingMode.OneWay }, IsReadOnly = true, ElementStyle = TryFindResource("Hex.CellText") as Style });
            for (int i = 0; i < Fields.Count; i++)
            {
                var field = Fields[i];
                _field.Columns.Add(new TableColumn
                {
                    Name = field.Header,
                    Offset = field.Offset,
                    Length = field.Length,
                    Maximum = field.Maximum,
                    Unit = field.Unit,
                    IsRunningTotal = field.IsRunningTotal,
                    FindHighByte = (record, row) => field.FindHighByte?.Invoke(record, row),
                    LastRowIsTotal = field.LastRowIsTotal
                });
                _choices.Add(null);
                var column = new CellColumn(this, i) { Header = field.Header, Width = field.Width };
                column.HeaderStyle = CreateHeaderStyle(field.ToolTip);
                Columns.Add(column);
            }
            if (DescribeRow != null) Columns.Add(new NoteColumn(this) { Header = "", IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        }

        protected override void OnInitialized(EventArgs e)
        {
            base.OnInitialized(e);
            Build();
        }

        private void ShowField(bool keepPosition)
        {
            for (int i = 0; i < Fields.Count; i++)
            {
                var field = Fields[i];
                _choices[i] = string.IsNullOrEmpty(field.ItemSource) ? null
                    : Choices.Create(field.ItemSource, AddressFormat.Index, field.Length * 2, string.IsNullOrEmpty(field.NullKey) ? (long?)null : HexConvert.ToInt(field.NullKey));
            }

            ItemsSource = _field.Rows.Select(r => new HexTableRow(this, r) { Note = DescribeRow?.Invoke(r.Index) }).ToList();
            IsEnabled = _field.IsAvailable && !_field.IsDisabled;
            if (_field.FirstRow > 0 && _field.FirstRow < Items.Count && !_editing)
                ScrollIntoView(Items[_field.FirstRow]);
        }

        private bool _editing;

        internal void Enter(int row, int column, long value)
        {
            var entering = new HexTableEditEventArgs(row, column, value);
            Entering?.Invoke(this, entering);
            if (entering.Cancel) return;
            _editing = true;
            try
            {
                if (_field.SetValue(row, column, value))
                {
                    if (row < Items.Count && column < Columns.Count)
                    {
                        CurrentCell = new DataGridCellInfo(Items[row], Columns.OfType<CellColumn>().ElementAt(column));
                        SelectedCells.Clear();
                        SelectedCells.Add(CurrentCell);
                        ScrollIntoView(Items[row]);
                    }
                }
                else FieldHost.Report(_field);
            }
            finally { _editing = false; }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            // Enter should not jump to the next row while a value is being confirmed.
            if (e.Key == Key.Enter)
            {
                CommitEdit(DataGridEditingUnit.Row, true);
                e.Handled = true;
            }
            base.OnPreviewKeyDown(e);
        }

        private sealed class NoteColumn : DataGridColumn
        {
            private readonly HexTable _table;
            public NoteColumn(HexTable table) => _table = table;

            protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
            {
                var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 4, 10, 4) };
                text.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
                text.SetBinding(TextBlock.TextProperty, new Binding(nameof(HexTableRow.NoteText)) { Mode = BindingMode.OneWay });
                var button = new Button { Content = "Unlock", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(10, 2, 0, 2), VerticalAlignment = VerticalAlignment.Center };
                button.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(HexTableRow.LockVisibility)) { Mode = BindingMode.OneWay });
                button.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(HexTableRow.UnlockHint)) { Mode = BindingMode.OneWay });
                ToolTipService.SetShowDuration(button, 60000);
                button.Click += (s, e) =>
                {
                    if (!(button.DataContext is HexTableRow row)) return;
                    _table.Unlocked?.Invoke(row.Index);
                    _table.ShowField(true);
                };
                DockPanel.SetDock(button, Dock.Left);
                return new DockPanel { Children = { button, text } };
            }

            protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem) => GenerateElement(cell, dataItem);
        }

        /// <summary>A column which shows text and edits with a number box or a drop-down.</summary>
        private sealed class CellColumn : DataGridColumn
        {
            private readonly HexTable _table;
            private readonly int _index;

            public CellColumn(HexTable table, int index)
            {
                _table = table;
                _index = index;
            }

            private HexTableColumn Definition => _table.Fields[_index];

            protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
            {
                var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 5, 10, 5) };
                // Has to be a binding: the grid reuses its cells for other rows while scrolling, without calling this again.
                text.SetBinding(TextBlock.TextProperty, new Binding($"[{_index}]") { Mode = BindingMode.OneWay });
                if (_table.DescribeRow != null) text.SetBinding(UIElement.OpacityProperty, new Binding(nameof(HexTableRow.ValueOpacity)) { Mode = BindingMode.OneWay });
                return _table._choices[_index]?.Any(c => EditLink.FindPlace(c) != null) == true ? AddEditLink(text) : text;
            }

            /// <summary>The same button as next to a drop-down.</summary>
            private FrameworkElement AddEditLink(TextBlock text)
            {
                var button = new Button { Focusable = false, Height = 26, Width = 26, Margin = new Thickness(0, 0, 6, 0) };
                button.SetResourceReference(StyleProperty, "Hex.IconButton");
                button.SetResourceReference(TagProperty, "Icon.Edit");
                ChoiceItem Find() => button.DataContext is HexTableRow row ? _table._choices[_index]?.FirstOrDefault(c => c.Key == (long)row.GetKey(_index)) : null;
                void Show()
                {
                    var item = Find();
                    bool hasPlace = EditLink.FindPlace(item) != null;
                    var note = (button.DataContext as HexTableRow)?.Note;
                    button.Visibility = hasPlace || note?.OpenLink != null ? Visibility.Visible : Visibility.Hidden;
                    button.ToolTip = hasPlace ? EditLink.CreateHint(item) : note?.LinkHint;
                }
                button.DataContextChanged += (s, e) => Show();
                button.Click += (s, e) =>
                {
                    if (Find() is ChoiceItem item && EditLink.FindPlace(item) != null) EditLink.Open(item.List, item.Index);
                    else (button.DataContext as HexTableRow)?.Note?.OpenLink?.Invoke();
                };
                DockPanel.SetDock(button, Dock.Right);
                return new DockPanel { Children = { button, text } };
            }

            protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem)
            {
                long value = (long)((HexTableRow)dataItem).GetKey(_index);
                var choices = _table._choices[_index];
                if (choices != null)
                {
                    var box = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(c => c.Key == value) };
                    // Picking an item is the whole edit.
                    box.DropDownClosed += (s, e) => _table.CommitEdit(DataGridEditingUnit.Row, true);
                    return box;
                }

                var range = _table._field.Range(((HexTableRow)dataItem).Index, _index);
                return new NumberBox
                {
                    HexDigits = Definition.IsHex ? Definition.Length * 2 : 0,
                    Minimum = range.Item1,
                    Maximum = range.Item2,
                    Increment = Definition.Unit,
                    Value = value,
                    ShowSteps = false
                };
            }

            protected override object PrepareCellForEdit(FrameworkElement editingElement, RoutedEventArgs editingEventArgs)
            {
                if (editingElement is NumberBox number)
                {
                    long before = number.Value;
                    number.Focus();
                    if (editingEventArgs is TextCompositionEventArgs typed && typed.Text.All(c => Uri.IsHexDigit(c)))
                    {
                        number.Text = typed.Text;
                        number.CaretIndex = number.Text.Length;
                    }
                    return before;
                }
                var box = (ComboBox)editingElement;
                box.Focus();
                var text = (editingEventArgs as TextCompositionEventArgs)?.Text;
                box.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (!DropDownSearch.Type(box, text)) box.IsDropDownOpen = true;
                }));
                return (box.SelectedItem as ChoiceItem)?.Key;
            }

            protected override bool CommitCellEdit(FrameworkElement editingElement)
            {
                var row = editingElement.DataContext as HexTableRow;
                long? value = null;
                if (editingElement is NumberBox number)
                {
                    number.Accept();
                    value = number.Value;
                }
                else if (((ComboBox)editingElement).SelectedItem is ChoiceItem item) value = item.Key;

                // The rows are replaced after a change, which the grid does not allow in the middle of an edit.
                if (row != null && value.HasValue && value != (long)row.GetKey(_index))
                    _table.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _table.Enter(row.Index, _index, value.Value)));
                return true;
            }
        }
    }
}
