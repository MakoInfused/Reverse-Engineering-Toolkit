using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using HexTools.Core;

namespace HexTools.Wpf
{
    public sealed class RecordItem
    {
        public RecordItem(SourceItem item, string list = null)
        {
            Index = item.Index;
            Name = ItemDetails.Describe(list, item);
            IsEnabled = item.Enabled;
        }

        public int Index { get; }
        public string Label => Index.ToString("X2", CultureInfo.InvariantCulture);
        public string Name { get; }
        public bool IsEnabled { get; }
        public override string ToString() => $"{Label}: {Name}";
    }

    /// <summary>
    /// A list on the left and the selected record on the right. The fields inside follow the selection.
    /// When the list comes from a definition file it can be edited here as well.
    /// </summary>
    [TemplatePart(Name = "PART_List", Type = typeof(ListBox))]
    [TemplatePart(Name = "PART_Filter", Type = typeof(TextBox))]
    [TemplatePart(Name = "PART_Address", Type = typeof(NumberBox))]
    public class RecordPage : ContentControl, IRecordSelector
    {
        /// <summary>
        /// For lists whose entries are more than a name and an address, for example because they are in the ROM. The page adds and removes them itself.
        /// Everything else works as in the other lists. There is no address to change.
        /// </summary>
        public sealed class ListEditor
        {
            /// <summary>Adds an entry in front of this one, or at the end.</summary>
            public Action<int> Insert { get; set; }
            public Action<int> Remove { get; set; }

            /// <summary>Sets the number of entries.</summary>
            public Action<int> Resize { get; set; }

            /// <summary>What happens when the whole list is reset.</summary>
            public string ResetMessage { get; set; }
        }

        private static readonly DependencyPropertyKey HasEditorPropertyKey =
            DependencyProperty.RegisterReadOnly(nameof(HasEditor), typeof(bool), typeof(RecordPage), new PropertyMetadata(false));
        public static readonly DependencyProperty HasEditorProperty = HasEditorPropertyKey.DependencyProperty;

        public static readonly RoutedUICommand Rename = Command("Rename", Key.F2);
        public static readonly RoutedUICommand Insert = Command("Insert before", Key.Insert);
        public static readonly RoutedUICommand Append = Command("Add at the end");
        public static readonly RoutedUICommand Delete = Command("Delete", Key.Delete, ModifierKeys.Control);
        public static readonly RoutedUICommand ResetItem = Command("Reset to default", Key.Delete);
        public static readonly RoutedUICommand ResetAll = Command("Reset the whole list");
        public static readonly RoutedUICommand ResizeList = Command("Set the number of items");
        public static readonly RoutedUICommand MoveUp = Command("Move up", Key.Up, ModifierKeys.Alt);
        public static readonly RoutedUICommand MoveDown = Command("Move down", Key.Down, ModifierKeys.Alt);
        public static readonly RoutedUICommand MoveTop = Command("Move to the top", Key.PageUp, ModifierKeys.Control);
        public static readonly RoutedUICommand MoveBottom = Command("Move to the bottom", Key.PageDown, ModifierKeys.Control);

        private static RoutedUICommand Command(string text, Key key = Key.None, ModifierKeys modifiers = ModifierKeys.None)
        {
            var command = new RoutedUICommand(text, text, typeof(RecordPage));
            if (key != Key.None) command.InputGestures.Add(new KeyGesture(key, modifiers));
            return command;
        }

        public static readonly DependencyProperty CanEditListProperty =
            DependencyProperty.Register(nameof(CanEditList), typeof(bool), typeof(RecordPage), new PropertyMetadata(false));

        public static readonly DependencyProperty IsContentScrolledProperty =
            DependencyProperty.Register(nameof(IsContentScrolled), typeof(bool), typeof(RecordPage), new PropertyMetadata(true));

        private ListBox _list;
        private TextBox _filter;
        private NumberBox _address;
        private IItemSource _source;
        private int _selected = -1;
        private bool _filling;
        private Point? _dragStart;

        static RecordPage()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(RecordPage), new FrameworkPropertyMetadata(typeof(RecordPage)));
        }

        public RecordPage()
        {
            Bind(Rename, () => RenameSelected());
            Bind(Insert, () => { if (_editor != null) _editor.Insert(_selected); else Edit(f => f.Insert(_selected), _selected); });
            Bind(Append, () => { if (_editor != null) _editor.Insert(_source.Items.Count); else Edit(f => f.Insert(f.Items.Count), int.MaxValue); }, needsSelection: false);
            Bind(Delete, () => { if (_editor != null) _editor.Remove(_selected); else Edit(f => f.Remove(_selected), _selected); });
            Bind(ResetItem, () => Edit(f =>
            {
                if (!f.ResetItem(_selected)) FieldHost.Report(RecordName, "This item is not part of the default list.");
            }, _selected));
            Bind(MoveUp, () => MoveTo(_selected - 1));
            Bind(MoveDown, () => MoveTo(_selected + 1));
            Bind(MoveTop, () => MoveTo(0));
            Bind(MoveBottom, () => MoveTo(int.MaxValue));
            Bind(ResetAll, () =>
            {
                if (Dialog.Confirm(this, "Reset the list?", _editor?.ResetMessage ?? "Every change to the names and addresses in this list will be lost.", "Reset"))
                    Edit(f => f.ResetAll(), _selected);
            }, needsSelection: false);
            Bind(ResizeList, () =>
            {
                long? count = InputDialog.AskNumber(this, "Number of items", "Items are added or removed at the end of the list.", _source.Items.Count, 1, 4096);
                if (count.HasValue && _editor != null) _editor.Resize((int)count.Value);
                else if (count.HasValue) Edit(f => f.Resize((int)count.Value), _selected);
            }, needsSelection: false);

            Loaded += (s, e) =>
            {
                Attach();
                if (_source != null) _source.Changed += OnSourceChanged;
                ItemDetails.Changed += OnDetailsChanged;
                // They can have changed while another page was shown.
                if (ItemDetails.Find(ItemSource) != null) FillList();
            };
            Unloaded += (s, e) =>
            {
                if (_source != null) _source.Changed -= OnSourceChanged;
                ItemDetails.Changed -= OnDetailsChanged;
            };
        }

        /// <summary>Name of the list in the <see cref="DefinitionCatalog"/>.</summary>
        public string ItemSource { get; set; }

        /// <summary>Leaves items out of the list, which can be edited better in another place. They keep their numbers.</summary>
        public Func<int, bool> IsShown { get; set; }

        /// <summary>Allows renaming, reordering and changing the addresses. Needs a definition file.</summary>
        public bool CanEditList
        {
            get => (bool)GetValue(CanEditListProperty);
            set => SetValue(CanEditListProperty, value);
        }

        /// <summary>Adds and removes the entries. Null when the definition file does it.</summary>
        public ListEditor Editor
        {
            get => _editor;
            set
            {
                _editor = value;
                SetValue(HasEditorPropertyKey, value != null);
            }
        }
        private ListEditor _editor;
        public bool HasEditor => (bool)GetValue(HasEditorProperty);

        /// <summary>Set to false for content which fills the page and scrolls by itself.</summary>
        public bool IsContentScrolled
        {
            get => (bool)GetValue(IsContentScrolledProperty);
            set => SetValue(IsContentScrolledProperty, value);
        }

        public event EventHandler SelectionChanged;

        /// <summary>Raised after the fields inside were loaded.</summary>
        public event EventHandler RecordLoaded;

        private IDefinitionFile File => _source as IDefinitionFile;
        public int RecordIndex => _selected;
        public int RecordOffset => _selected >= 0 && _selected < (_source?.Items.Count ?? 0) ? _source.Items[_selected].Address ?? 0 : 0;
        public string RecordName => _selected >= 0 && _selected < (_source?.Items.Count ?? 0) ? _source.Items[_selected].Name : "";

        public int SelectedIndex
        {
            get => _selected;
            set => Select(value);
        }

        /// <summary>Selects a record, also when the list is filtered.</summary>
        public void Show(int index)
        {
            if (_filter != null) _filter.Text = "";
            Select(index);
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _list = GetTemplateChild("PART_List") as ListBox;
            _filter = GetTemplateChild("PART_Filter") as TextBox;
            _address = GetTemplateChild("PART_Address") as NumberBox;

            if (_filter != null) _filter.TextChanged += (s, e) => FillList();
            if (_address != null)
            {
                _address.Maximum = 0xFFFFFF;
                _address.ValueEntered += (s, e) => Edit(f => f.SetAddress(_selected, (int)_address.Value), _selected);
            }
            if (_list != null)
            {
                _list.SelectionChanged += OnListSelectionChanged;
                _list.MouseDoubleClick += (s, e) => { if (CanEditList && ItemAt(e.GetPosition(_list)) != null) RenameSelected(); };
                _list.PreviewMouseLeftButtonDown += (s, e) => _dragStart = CanEditList ? e.GetPosition(_list) : (Point?)null;
                _list.PreviewMouseMove += OnListMouseMove;
                _list.AllowDrop = true;
                _list.Drop += OnListDrop;
            }
            FillList();
            ShowAddress();
        }

        private void Attach()
        {
            if (_source != null || FieldHost.InDesigner(this)) return;
            _source = DefinitionCatalog.Find(ItemSource) ?? throw new InvalidOperationException($"There is no list named \"{ItemSource}\".");
            FillList();
            if (_selected < 0) Select(0);
        }

        private void OnDetailsChanged(object sender, EventArgs e)
        {
            if (ItemDetails.Find(ItemSource) != null) FillList();
        }

        private void OnSourceChanged(object sender, EventArgs e)
        {
            int selected = Math.Min(_selected, _source.Items.Count - 1);
            FillList();
            _selected = -1;
            Select(selected);
        }

        private void FillList()
        {
            if (_list == null || _source == null) return;
            string filter = _filter?.Text.Trim() ?? "";
            _filling = true;
            _list.ItemsSource = _source.Items.Where(i => IsShown?.Invoke(i.Index) != false).Select(i => new RecordItem(i, ItemSource))
                .Where(i => filter.Length == 0 || i.ToString().IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            _filling = false;
            SyncList();
        }

        private void SyncList()
        {
            if (_list == null) return;
            _filling = true;
            _list.SelectedItem = _list.Items.OfType<RecordItem>().FirstOrDefault(i => i.Index == _selected);
            if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
            _filling = false;
        }

        private void OnListSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            e.Handled = true;
            if (!_filling && _list.SelectedItem is RecordItem item) Select(item.Index);
        }

        private void Select(int index)
        {
            Attach();
            if (_source == null) return;
            index = Math.Max(-1, Math.Min(index, _source.Items.Count - 1));
            if (index == _selected) return;
            _selected = index;
            SyncList();
            ShowAddress();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            ReloadFields();
        }

        /// <summary>Shows the current bytes of the ROM.</summary>
        public void ReloadFields()
        {
            Attach();
            if (Content is DependencyObject content) FieldHost.Reload(content);
            RecordLoaded?.Invoke(this, EventArgs.Empty);
        }

        private void ShowAddress()
        {
            if (_address == null) return;
            _address.Value = RecordOffset;
            _address.IsEnabled = _selected >= 0;
        }

        #region Editing the list

        private void Bind(ICommand command, Action action, bool needsSelection = true) => CommandBindings.Add(new CommandBinding(command,
            (s, e) => action(),
            (s, e) =>
            {
                // Leave keys such as Delete to text boxes.
                bool typing = Keyboard.FocusedElement is TextBoxBase && !(e.Source is ButtonBase) && !(e.OriginalSource is MenuItem);
                e.CanExecute = CanEditList && File != null && !typing && (!needsSelection || _selected >= 0);
                if (typing) e.ContinueRouting = true;
            }));

        private void Edit(Action<IDefinitionFile> edit, int select)
        {
            if (File == null) return;
            try
            {
                edit(File);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                FieldHost.Report("List", $"The list could not be saved. {ex.Message}");
            }
            Select(select);
            _list?.Focus();
        }

        private void MoveTo(int index)
        {
            index = Math.Max(0, Math.Min(index, _source.Items.Count - 1));
            int from = _selected;
            Edit(f => f.Move(from, index), index);
        }

        private void RenameSelected()
        {
            string name = InputDialog.AskText(this, "Rename", $"New name for {_selected:X2}: {RecordName}", RecordName);
            if (name != null) Edit(f => f.Rename(_selected, name), _selected);
        }

        private RecordItem ItemAt(Point point)
        {
            var element = _list.InputHitTest(point) as DependencyObject;
            while (element != null && !(element is ListBoxItem))
                element = element is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            return (element as ListBoxItem)?.DataContext as RecordItem;
        }

        private void OnListMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragStart == null || e.LeftButton != MouseButtonState.Pressed || !(_list.SelectedItem is RecordItem item)) return;
            var distance = e.GetPosition(_list) - _dragStart.Value;
            if (Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance * 2 || ItemAt(_dragStart.Value) == null) return;
            _dragStart = null;
            DragDrop.DoDragDrop(_list, item, DragDropEffects.Move);
        }

        private void OnListDrop(object sender, DragEventArgs e)
        {
            if (!CanEditList || !(e.Data.GetData(typeof(RecordItem)) is RecordItem item) || item.Index != _selected) return;
            var target = ItemAt(e.GetPosition(_list));
            MoveTo(target?.Index ?? int.MaxValue);
        }

        #endregion
    }
}
