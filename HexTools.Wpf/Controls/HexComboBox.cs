using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HexTools.Core;

namespace HexTools.Wpf
{
    public sealed class ChoiceItem
    {
        public ChoiceItem(long key, string name, int digits)
        {
            // Pointers are often stored without their bank.
            Key = key & HexConvert.MaxValue((digits + 1) / 2);
            key = Key;
            Name = name;
            KeyText = key.ToString("X" + digits, CultureInfo.InvariantCulture);
        }

        public long Key { get; }
        public string Name { get; }
        public string KeyText { get; }

        /// <summary>The list this comes from and its number there, for <see cref="EditLink"/>. Null when it comes from nowhere.</summary>
        public string List { get; set; }
        public int Index { get; set; }
        public override string ToString() => $"{KeyText}: {Name}";
    }

    /// <summary>Builds choices from the lists in <see cref="DefinitionCatalog"/>.</summary>
    public static class Choices
    {
        /// <param name="sources">One or more list names, separated by commas.</param>
        /// <param name="nullKey">Adds a "None" entry with this key.</param>
        public static List<ChoiceItem> Create(string sources, AddressFormat format, int digits, long? nullKey)
        {
            var items = new List<ChoiceItem>();
            var layout = format == AddressFormat.PC || format == AddressFormat.Console ? RomDocument.Current.Layout : null;
            foreach (string name in (sources ?? "").Split(','))
                foreach (var item in DefinitionCatalog.Find(name)?.Items ?? new SourceItem[0])
                    items.Add(new ChoiceItem(item.Address.HasValue ? HexConvert.ConvertAddress(item.Address.Value, format, items.Count, layout) : items.Count, ItemDetails.Describe(name, item), digits) { List = name.Trim(), Index = item.Index });
            if (nullKey.HasValue) items.Add(new ChoiceItem(nullKey.Value, "None", digits));
            return items;
        }

        public static void Watch(string sources, EventHandler handler, bool add)
        {
            ItemDetails.Changed -= handler;
            if (add) ItemDetails.Changed += handler;
            foreach (string name in (sources ?? "").Split(','))
            {
                var source = DefinitionCatalog.Find(name);
                if (source == null) continue;
                source.Changed -= handler;
                if (add) source.Changed += handler;
            }
        }
    }

    /// <summary>
    /// A drop-down which does not change when the page is scrolled over it. When its choices are items of a list which can be edited
    /// somewhere else, it has a button which leads there.
    /// </summary>
    public class ChoiceBox : ComboBox
    {
        /// <summary>Set to false to have no button for editing, even if there is a place for it.</summary>
        public bool AllowEditLink { get; set; } = true;

        /// <summary>Whether there is a button which opens the <see cref="ItemPicker"/>. Without a value, there is one when the choices have pictures.</summary>
        public bool? HasPicker
        {
            get => _hasPicker;
            set
            {
                _hasPicker = value;
                ShowEditLink();
            }
        }
        private bool? _hasPicker;
        public string PickerTitle { get; set; } = "Choose";

        /// <summary>Whether there is a search box above the choices. Without a value it is the same as for all drop-downs, see <see cref="DropDownSearch"/>.</summary>
        public bool? IsSearchable
        {
            get => DropDownSearch.GetIsSearchable(this);
            set => DropDownSearch.SetIsSearchable(this, value);
        }

        /// <summary>Shows a choice which cannot be changed.</summary>
        public bool IsFixed
        {
            get => EditLink.GetIsFixed(this);
            set => EditLink.SetIsFixed(this, value);
        }

        public ChoiceBox()
        {
            CommandBindings.Add(new CommandBinding(EditLink.Command, (s, e) => EditSelected(), (s, e) => e.CanExecute = AllowEditLink && EditLink.FindPlace(SelectedItem as ChoiceItem) != null));
            CommandBindings.Add(new CommandBinding(ItemPicker.Command, (s, e) => Choose(), (s, e) => e.CanExecute = ItemPicker.GetIsShown(this) && !IsFixed));
        }

        /// <summary>Lets the user choose in a window with pictures.</summary>
        public void Choose()
        {
            var items = Items.OfType<ChoiceItem>().ToList();
            long? chosen = ItemPicker.Ask(this, PickerTitle, view => ItemPictures.CreateList(items), (SelectedItem as ChoiceItem)?.Key ?? -1, key => items.FirstOrDefault(i => i.Key == key)?.KeyText);
            if (chosen != null) SelectedItem = items.First(i => i.Key == chosen);
        }

        /// <summary>Goes to the place where the selected item can be edited.</summary>
        public void EditSelected()
        {
            var item = SelectedItem as ChoiceItem;
            if (AllowEditLink && EditLink.FindPlace(item) != null) EditLink.Open(item.List, item.Index);
        }

        private void ShowEditLink()
        {
            // The button is there for all choices of a list, so that nothing moves when another one is selected.
            EditLink.SetIsShown(this, AllowEditLink && Items.OfType<ChoiceItem>().Select(i => i.List).Distinct().Any(l => l != null && EditLink.Describe(l) != null));
            ItemPicker.SetIsShown(this, HasPicker ?? Items.OfType<ChoiceItem>().Select(i => i.List).Distinct().Any(l => l != null && ItemPictures.Find(l) != null));
            EditLink.SetHint(this, EditLink.CreateHint(SelectedItem as ChoiceItem));
            CommandManager.InvalidateRequerySuggested();
        }

        protected override void OnItemsSourceChanged(System.Collections.IEnumerable oldValue, System.Collections.IEnumerable newValue)
        {
            base.OnItemsSourceChanged(oldValue, newValue);
            ShowEditLink();
        }

        protected override void OnSelectionChanged(SelectionChangedEventArgs e)
        {
            base.OnSelectionChanged(e);
            ShowEditLink();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (IsFixed && e.Key != Key.Tab && Keyboard.Modifiers == ModifierKeys.None) e.Handled = true;
            base.OnPreviewKeyDown(e);
        }

        protected override void OnPreviewTextInput(TextCompositionEventArgs e)
        {
            if (IsFixed) e.Handled = true;
            base.OnPreviewTextInput(e);
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            if (!IsDropDownOpen)
            {
                e.Handled = true;
                (Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
                return;
            }
            base.OnPreviewMouseWheel(e);
        }
    }

    /// <summary>A number in the ROM which stands for an item of a list.</summary>
    public class HexComboBox : ChoiceBox, IFieldControl
    {
        private readonly NumberField _field = new NumberField();
        private bool _loading, _writing;

        public HexComboBox()
        {
            IsEnabled = FieldHost.InDesigner(this);
            _field.Loaded += (s, e) => ShowField();
            Loaded += (s, e) =>
            {
                Choices.Watch(ItemSource, OnItemsChanged, true);
                Fill();
            };
            Unloaded += (s, e) => Choices.Watch(ItemSource, OnItemsChanged, false);
        }

        public RomField Field => _field;

        [TypeConverter(typeof(HexIntConverter))]
        public int Offset
        {
            get => _field.Offset;
            set => _field.Offset = value;
        }

        /// <summary>Bytes in the ROM.</summary>
        public int Length
        {
            get => _field.Length;
            set => _field.Length = value;
        }

        /// <summary>Names of lists in the <see cref="DefinitionCatalog"/>, separated by commas.</summary>
        public string ItemSource { get; set; }

        /// <summary>What the ROM stores: the address of the item in some format, or its index.</summary>
        public AddressFormat KeyFormat { get; set; }

        /// <summary>The number which means nothing is selected, such as 0xFF. Leave empty when there is none.</summary>
        public string NullKey { get; set; }

        public bool IsNull => !string.IsNullOrEmpty(NullKey) && _field.Value == HexConvert.ToInt(NullKey);
        public long Key => _field.Value;

        /// <summary>Raised after the field was loaded or changed.</summary>
        public event EventHandler FieldChanged;

        private void OnItemsChanged(object sender, EventArgs e)
        {
            // The items cannot be replaced while a selection is still going on, so this waits until the own change is done.
            if (_writing) Dispatcher.BeginInvoke(new Action(Fill));
            // Details only change the names of some lists.
            else if (sender != null || ItemSource?.Split(',').Any(l => ItemDetails.Find(l.Trim()) != null) == true) Fill();
        }

        private void ShowField()
        {
            Fill();
            IsEnabled = _field.IsAvailable;
            FieldChanged?.Invoke(this, EventArgs.Empty);
        }

        private void Fill()
        {
            if (FieldHost.InDesigner(this)) return;
            _loading = true;
            long? nullKey = string.IsNullOrEmpty(NullKey) ? (long?)null : HexConvert.ToInt(NullKey);
            var items = Choices.Create(ItemSource, KeyFormat, Length * 2, nullKey);
            var selected = items.FirstOrDefault(i => i.Key == _field.Value);
            if (selected == null && _field.IsAvailable)
            {
                // Keep showing what is in the ROM, even when it is not on the list.
                selected = new ChoiceItem(_field.Value, "(not in the list)", Length * 2);
                items.Add(selected);
            }
            ItemsSource = items;
            SelectedItem = _field.IsAvailable ? selected : null;
            _loading = false;
        }

        protected override void OnSelectionChanged(SelectionChangedEventArgs e)
        {
            base.OnSelectionChanged(e);
            if (_loading || !(SelectedItem is ChoiceItem item)) return;
            _writing = true;
            bool isWritten;
            try { isWritten = _field.SetValue(item.Key); }
            finally { _writing = false; }
            if (!isWritten)
            {
                FieldHost.Report(_field);
                Fill();
                return;
            }
            FieldChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
