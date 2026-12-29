using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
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
        public DataGridLength Width { get; set; } = DataGridLength.Auto;
        [TypeConverter(typeof(HexIntConverter))] public int Offset { get; set; }
        public int Length { get; set; } = 1;
        public long Maximum { get; set; } = long.MaxValue;
        public bool IsRunningTotal { get; set; }
        public bool LastRowIsTotal { get; set; }

        /// <summary>Shows hexadecimal numbers.</summary>
        public bool IsHex { get; set; }

        /// <summary>Shows a drop-down with the items of these lists.</summary>
        public string ItemSource { get; set; }

        /// <summary>The number for "None", or empty.</summary>
        public string NullKey { get; set; }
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

        /// <summary>Title of the column with the row numbers, or empty to hide it.</summary>
        public string NumberHeader { get; set; } = "";

        public Collection<HexTableColumn> Fields { get; } = new Collection<HexTableColumn>();

        /// <summary>Set to false to block edits without disabling scrolling.</summary>
        public bool AllowEdit
        {
            get => !IsReadOnly;
            set => IsReadOnly = !value;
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

        private void Build()
        {
            if (_built && _choices.Count == Fields.Count) return;
            _built = true;
            Columns.Clear();
            _field.Columns.Clear();
            _choices.Clear();
            if (NumberHeader.Length > 0)
                Columns.Add(new DataGridTextColumn { Header = NumberHeader, Binding = new Binding(nameof(HexTableRow.Number)) { Mode = BindingMode.OneWay }, IsReadOnly = true, ElementStyle = TryFindResource("Hex.CellText") as Style });
            for (int i = 0; i < Fields.Count; i++)
            {
                var field = Fields[i];
                _field.Columns.Add(new TableColumn
                {
                    Name = field.Header,
                    Offset = field.Offset,
                    Length = field.Length,
                    Maximum = field.Maximum,
                    IsRunningTotal = field.IsRunningTotal,
                    LastRowIsTotal = field.LastRowIsTotal
                });
                _choices.Add(null);
                Columns.Add(new CellColumn(this, i) { Header = field.Header, Width = field.Width });
            }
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

            ItemsSource = _field.Rows.Select(r => new HexTableRow(this, r)).ToList();
            IsEnabled = _field.IsAvailable && !_field.IsDisabled;
            if (_field.FirstRow > 0 && _field.FirstRow < Items.Count && !_editing)
                ScrollIntoView(Items[_field.FirstRow]);
        }

        private bool _editing;

        internal void Enter(int row, int column, long value)
        {
            _editing = true;
            try
            {
                if (_field.SetValue(row, column, value))
                {
                    if (row < Items.Count && column < Columns.Count)
                    {
                        CurrentCell = new DataGridCellInfo(Items[row], Columns[column + Columns.Count - Fields.Count]);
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
                    button.Visibility = EditLink.FindPlace(item) == null ? Visibility.Hidden : Visibility.Visible;
                    button.ToolTip = EditLink.CreateHint(item);
                }
                button.DataContextChanged += (s, e) => Show();
                button.Click += (s, e) => { if (Find() is ChoiceItem item && EditLink.FindPlace(item) != null) EditLink.Open(item.List, item.Index); };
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
                box.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => box.IsDropDownOpen = true));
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
