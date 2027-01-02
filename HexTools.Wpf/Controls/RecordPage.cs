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
        public static readonly RoutedUICommand ChooseOrder = Command("Order of the list");

        private static readonly DependencyPropertyKey CanGrowPropertyKey =
            DependencyProperty.RegisterReadOnly(nameof(CanGrow), typeof(bool), typeof(RecordPage), new PropertyMetadata(false));
        public static readonly DependencyProperty CanGrowProperty = CanGrowPropertyKey.DependencyProperty;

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
        private RecordItem _dragged;

        static RecordPage()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(RecordPage), new FrameworkPropertyMetadata(typeof(RecordPage)));
        }

        public RecordPage()
        {
            Bind(Rename, () => RenameSelected());
            Bind(Insert, () => { if (_editor != null) _editor.Insert(_selected); else Edit(f => f.Insert(_selected), _selected); });
            Bind(Append, () => { if (Growing != null) Grow(l => l.Add(_selected)); else if (_editor != null) _editor.Insert(_source.Items.Count); else AddToFile(); }, needsSelection: false);
            Bind(Delete, () => { if (Growing != null) RemoveSelected(); else if (_editor != null) _editor.Remove(_selected); else Edit(f => f.Remove(_selected), _selected); });
            Bind(ResetItem, () => Edit(f =>
            {
                if (!f.ResetItem(_selected)) FieldHost.Report(RecordName, "This item is not part of the default list.");
            }, _selected));
            Bind(MoveUp, () => MoveBy(-1));
            Bind(MoveDown, () => MoveBy(1));
            Bind(MoveTop, () => MoveBy(-0x10000));
            Bind(MoveBottom, () => MoveBy(0x10000));
            Bind(ChooseOrder, ShowOrders, needsSelection: false);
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

        /// <summary>The list belongs to the ROM and can get more entries there. See <see cref="IGrowingList"/>.</summary>
        public bool CanGrow => (bool)GetValue(CanGrowProperty);
        private IGrowingList Growing => _source as IGrowingList ?? (CanEditList ? null : File?.Addition as IGrowingList);

        /// <summary>Set to false for content which fills the page and scrolls by itself.</summary>
        public bool IsContentScrolled
        {
            get => (bool)GetValue(IsContentScrolledProperty);
            set => SetValue(IsContentScrolledProperty, value);
        }

        /// <summary>Why entries cannot be added and removed. The buttons are there for every list, and this is their tooltip while they do not work.</summary>
        public string FixedReason
        {
            get => (string)GetValue(FixedReasonProperty);
            set => SetValue(FixedReasonProperty, value);
        }

        /// <summary>Why the selected entry cannot be removed, for lists with another reason than the usual one.</summary>
        public string NotRemovable { get; set; }

        public static readonly DependencyProperty FixedReasonProperty = DependencyProperty.Register(nameof(FixedReason), typeof(string), typeof(RecordPage), new PropertyMetadata(null, (d, e) => ((RecordPage)d).ShowHints()));
        private static readonly DependencyPropertyKey AddHintPropertyKey = DependencyProperty.RegisterReadOnly(nameof(AddHint), typeof(string), typeof(RecordPage), new PropertyMetadata("Add an entry at the end"));
        private static readonly DependencyPropertyKey DeleteHintPropertyKey = DependencyProperty.RegisterReadOnly(nameof(DeleteHint), typeof(string), typeof(RecordPage), new PropertyMetadata("Delete the selected entry (Ctrl+Delete)"));
        public static readonly DependencyProperty AddHintProperty = AddHintPropertyKey.DependencyProperty, DeleteHintProperty = DeleteHintPropertyKey.DependencyProperty;

        /// <summary>The tooltips of the buttons. They say why something is not possible.</summary>
        public string AddHint => (string)GetValue(AddHintProperty);
        public string DeleteHint => (string)GetValue(DeleteHintProperty);

        private void ShowHints()
        {
            SetValue(AddHintPropertyKey, FixedReason ?? "Add an entry at the end");
            SetValue(DeleteHintPropertyKey, FixedReason ?? (Growing != null && _selected >= 0 && !Growing.CanRemove(_selected) ? NotRemovable ?? "Only entries which were added can be removed. The game uses the others by their ID." : "Delete the selected entry (Ctrl+Delete)"));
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
                _list.MouseDoubleClick += (s, e) => { if ((CanEditList || CanGrow) && ItemAt(e.GetPosition(_list)) != null) RenameSelected(); };
                _list.PreviewMouseLeftButtonDown += (s, e) =>
                {
                    _dragStart = e.GetPosition(_list);
                    // The selection can change on the way, so this is what counts.
                    _dragged = ItemAt(_dragStart.Value);
                };
                _list.DragOver += (s, e) =>
                {
                    e.Effects = e.Data.GetData(typeof(RecordItem)) == _dragged && _dragged != null ? DragDropEffects.Move : DragDropEffects.None;
                    e.Handled = true;
                };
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
            SetValue(CanGrowPropertyKey, Growing != null);
            ShowHints();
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
            _list.ItemsSource = Shown().Where(i => filter.Length == 0 || i.ToString().IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            _filling = false;
            SyncList();
        }

        private ListOrder Order => (string.IsNullOrEmpty(ItemSource) ? null : ListOrder.Load(ItemSource)) ?? new ListOrder();

        /// <summary>The whole list in the order of the user. Gaps are left out.</summary>
        private IEnumerable<RecordItem> Shown() => Order.Sort(_source.Items.Where(i => (i.Enabled || Growing == null) && IsShown?.Invoke(i.Index) != false).Select(i => new RecordItem(i, ItemSource)).ToList());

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
            ShowHints();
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
                e.CanExecute = _source != null && !typing && (!needsSelection || _selected >= 0) && CanUse(command);
                if (typing) e.ContinueRouting = true;
            }));

        private bool CanUse(ICommand command)
        {
            if (command == ChooseOrder) return true;
            if (command == MoveUp || command == MoveDown || command == MoveTop || command == MoveBottom) return true;
            if (FixedReason != null && (command == Append || command == Insert || command == Delete || command == ResizeList)) return false;
            if (CanEditList && File != null) return true;
            return Growing != null && (command == Append || command == Rename || command == Delete && Growing.CanRemove(_selected));
        }

        private void Grow(Func<IGrowingList, int> edit)
        {
            int index = _selected;
            try { index = edit(Growing); }
            catch (InvalidOperationException ex) { FieldHost.Report("List", ex.Message); }
            Show(index);
            _list?.Focus();
        }

        /// <summary>True when the user wants to choose the place of new entries, even for lists which can find one.</summary>
        public static Func<bool> IsManual { get; set; } = () => false;

        private void AddToFile()
        {
            var addition = File.Addition;
            try
            {
                if (addition == null || IsManual())
                {
                    long? address = InputDialog.AskNumber(this, "New entry", "Where is the data of the new entry in the ROM? The list only knows the place, nothing is added to the ROM. An address which another entry has is another name for the same data.", RecordOffset, 0, 0xFFFFFF, 6);
                    if (address == null) return;
                    int index = File.FileCount;
                    Edit(f =>
                    {
                        f.Insert(index);
                        f.SetAddress(index, (int)address.Value);
                    }, index);
                }
                else
                {
                    var before = File.Items.Count;
                    addition.Add(_selected < 0 ? null : File.ItemAt(_selected));
                    if (File.Items.Count > before) Show(File.Items.Count - 1);
                    _list?.Focus();
                }
            }
            catch (InvalidOperationException ex) { FieldHost.Report("List", ex.Message); }
        }

        private void RemoveSelected()
        {
            int index = _selected, before = _source.Items.Take(index).LastOrDefault(i => i.Enabled)?.Index ?? 0;
            Grow(l =>
            {
                l.Remove(index);
                return before;
            });
        }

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
            catch (InvalidOperationException ex)
            {
                FieldHost.Report("List", ex.Message);
                return;
            }
            Select(select);
            _list?.Focus();
        }

        private void MoveBy(int distance)
        {
            var shown = Shown().ToList();
            MoveInOrder(shown, _selected, shown.FindIndex(i => i.Index == _selected) + distance);
        }

        /// <summary>Moving something turns on the custom order, which starts as the one which is shown now. The entries keep their IDs, because the game and other lists use them.</summary>
        private void MoveInOrder(List<RecordItem> shown, int index, int to)
        {
            int from = shown.FindIndex(i => i.Index == index);
            to = Math.Max(0, Math.Min(to, shown.Count - 1));
            if (from < 0 || from == to) return;
            var item = shown[from];
            shown.RemoveAt(from);
            shown.Insert(to, item);
            ListOrder.Save(ItemSource, new ListOrder { Sorting = ListSorting.Own, Own = shown.Select(i => i.Index).ToList() });
            FillList();
            _list?.Focus();
        }

        private void ShowOrders()
        {
            var menu = new ContextMenu { PlacementTarget = _list, Placement = PlacementMode.Bottom };
            foreach (var (sorting, text) in new[] { (ListSorting.Number, "By ID"), (ListSorting.Name, "By name"), (ListSorting.Own, "Custom order") })
            {
                var item = new MenuItem { Header = text, IsChecked = Order.Sorting == sorting };
                if (sorting == ListSorting.Own) item.ToolTip = "Move entries with the arrows or with the mouse. This turns on by itself when you do. They keep their IDs, so the game does not change.";
                item.Click += (s, e) => SetSorting(sorting);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        /// <summary>Changes the order in which the list is shown. The one of the user is kept for the next time.</summary>
        public void SetSorting(ListSorting sorting)
        {
            var own = Order.Own;
            if (sorting == ListSorting.Own && own == null) own = Shown().Select(i => i.Index).ToList();
            ListOrder.Save(ItemSource, new ListOrder { Sorting = sorting, Own = own });
            FillList();
        }

        private void RenameSelected()
        {
            string name = InputDialog.AskText(this, "Rename", $"New name for {_selected:X2}: {RecordName}", RecordName);
            if (name == null) return;
            if (Growing == null) Edit(f => f.Rename(_selected, name), _selected);
            else Grow(l =>
            {
                l.Rename(_selected, name);
                return _selected;
            });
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
            if (_dragStart == null || e.LeftButton != MouseButtonState.Pressed || _dragged == null) return;
            var distance = e.GetPosition(_list) - _dragStart.Value;
            if (Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
            _dragStart = null;
            // The list has the mouse while a button is down, and would select everything on the way.
            _list.ReleaseMouseCapture();
            DragDrop.DoDragDrop(_list, new DataObject(typeof(RecordItem), _dragged), DragDropEffects.Move);
        }

        private void OnListDrop(object sender, DragEventArgs e)
        {
            if (!(e.Data.GetData(typeof(RecordItem)) is RecordItem item) || item != _dragged) return;
            DropItem(item, ItemAt(e.GetPosition(_list)));
        }

        /// <param name="target">What the mouse was on, or null for the end of the list.</param>
        private void DropItem(RecordItem item, RecordItem target)
        {
            var shown = Shown().ToList();
            MoveInOrder(shown, item.Index, target == null ? int.MaxValue : shown.FindIndex(i => i.Index == target.Index));
        }

        #endregion
    }
}
