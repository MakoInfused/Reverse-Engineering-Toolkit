using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>A location with the bytes for on and off, see <see cref="SwitchPatch"/>.</summary>
    public sealed class HexPatch
    {
        [TypeConverter(typeof(HexIntConverter))] public int Offset { get; set; }
        public int Length { get; set; } = 1;
        [TypeConverter(typeof(HexIntConverter))] public int On { get; set; } = 1;
        [TypeConverter(typeof(HexIntConverter))] public int Off { get; set; }
    }

    /// <summary>An option which is on when all of its patches are applied.</summary>
    public class HexCheckBox : CheckBox, IFieldControl
    {
        private readonly SwitchField _field = new SwitchField();

        public HexCheckBox()
        {
            IsEnabled = FieldHost.InDesigner(this);
            Patches.CollectionChanged += (s, e) => _field.Patches = Patches
                .Select(p => new SwitchPatch { Offset = p.Offset, Length = p.Length, On = p.On, Off = p.Off }).ToArray();
            _field.Loaded += (s, e) => ShowField();
        }

        public RomField Field => _field;
        public ObservableCollection<HexPatch> Patches { get; } = new ObservableCollection<HexPatch>();

        /// <summary>See <see cref="SwitchField.OffValue"/>.</summary>
        public Func<long> OffValue
        {
            get => _field.OffValue;
            set => _field.OffValue = value;
        }

        /// <summary>Raised before the user changes it. IsChecked is still the old value.</summary>
        public event EventHandler<CancelEventArgs> Changing;

        /// <summary>Raised after the field was loaded or changed.</summary>
        public event EventHandler FieldChanged;

        private void ShowField()
        {
            IsChecked = _field.IsAvailable && _field.Value;
            IsEnabled = _field.IsAvailable;
            FieldChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnClick()
        {
            var args = new CancelEventArgs();
            Changing?.Invoke(this, args);
            if (args.Cancel) return;
            base.OnClick();
            if (!_field.SetValue(IsChecked == true)) FieldHost.Report(_field);
            ShowField();
        }
    }

    /// <summary>One bit out of a run of bits which is shared by several records.</summary>
    public class HexPackedCheckBox : CheckBox, IFieldControl
    {
        private readonly PackedFlagField _field = new PackedFlagField();

        public HexPackedCheckBox()
        {
            IsEnabled = FieldHost.InDesigner(this);
            _field.Loaded += (s, e) =>
            {
                IsChecked = _field.IsAvailable && _field.Value;
                IsEnabled = _field.IsAvailable;
            };
        }

        public RomField Field => _field;

        [TypeConverter(typeof(HexIntConverter))]
        public int Offset
        {
            get => _field.Offset;
            set => _field.Offset = value;
        }

        /// <summary>Added to the record number.</summary>
        public int Order
        {
            get => _field.Order;
            set => _field.Order = value;
        }

        protected override void OnClick()
        {
            base.OnClick();
            if (_field.SetValue(IsChecked == true)) return;
            FieldHost.Report(_field);
            IsChecked = _field.Value;
        }
    }

    /// <summary>The eight flags of a byte.</summary>
    public class HexFlags : UniformGrid, IFieldControl
    {
        private readonly FlagsField _field = new FlagsField();
        private string _labels = "";
        private string _hints = "";

        public HexFlags()
        {
            _field.Loaded += (s, e) => ShowField();
        }

        public RomField Field => _field;

        [TypeConverter(typeof(HexIntConverter))]
        public int Offset
        {
            get => _field.Offset;
            set => _field.Offset = value;
        }

        /// <summary>The names from the highest to the lowest bit, separated by "|".</summary>
        public string Labels
        {
            get => _labels;
            set
            {
                _labels = value;
                Children.Clear();
                foreach (string label in value.Split('|')) Children.Add(CreateBox(Children.Count, label.Trim()));
                ShowHints();
            }
        }

        /// <summary>The tooltips in the order of the labels, separated by "|". Flags without one stay empty.</summary>
        public string Hints
        {
            get => _hints;
            set
            {
                _hints = value;
                ShowHints();
            }
        }

        private void ShowHints()
        {
            string[] hints = _hints.Split('|');
            for (int i = 0; i < Children.Count; i++)
            {
                string hint = i < hints.Length ? hints[i].Trim() : "";
                ((CheckBox)Children[i]).ToolTip = hint == "" ? null : hint;
            }
        }

        private CheckBox CreateBox(int flag, string label)
        {
            var box = new CheckBox { Content = label, IsEnabled = FieldHost.InDesigner(this) };
            ToolTipService.SetShowDuration(box, 60000);
            box.Click += (s, e) =>
            {
                if (_field.Set(flag, box.IsChecked == true)) return;
                FieldHost.Report(_field);
                ShowField();
            };
            return box;
        }

        private void ShowField()
        {
            for (int i = 0; i < Children.Count; i++)
            {
                var box = (CheckBox)Children[i];
                box.IsChecked = _field.IsAvailable && _field[i];
                box.IsEnabled = _field.IsAvailable;
            }
        }
    }
}
