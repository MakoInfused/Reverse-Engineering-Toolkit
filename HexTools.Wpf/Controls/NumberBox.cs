using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>
    /// A text box for whole numbers. Enter or leaving the box accepts, Escape goes back, the arrow keys step.
    /// </summary>
    public class NumberBox : TextBox
    {
        public static readonly RoutedCommand StepUp = new RoutedCommand(nameof(StepUp), typeof(NumberBox));
        public static readonly RoutedCommand StepDown = new RoutedCommand(nameof(StepDown), typeof(NumberBox));

        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(long), typeof(NumberBox),
            new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((NumberBox)d).OnValueChanged()));

        public static readonly DependencyProperty ShowStepsProperty = DependencyProperty.Register(nameof(ShowSteps), typeof(bool), typeof(NumberBox), new PropertyMetadata(true));

        public NumberBox()
        {
            CommandBindings.Add(new CommandBinding(StepUp, (s, e) => Step(1)));
            CommandBindings.Add(new CommandBinding(StepDown, (s, e) => Step(-1)));
            DataObject.AddPastingHandler(this, OnPaste);
            ShowValue();
        }

        public long Value
        {
            get => (long)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public bool ShowSteps
        {
            get => (bool)GetValue(ShowStepsProperty);
            set => SetValue(ShowStepsProperty, value);
        }

        public long Minimum { get; set; }
        public long Maximum { get; set; } = long.MaxValue;
        public long Increment { get; set; } = 1;

        /// <summary>Only multiples of this can be entered. Everything else is rounded down.</summary>
        public long Multiple { get; set; } = 1;

        /// <summary>Digits to show in hexadecimal, or 0 for decimal.</summary>
        public int HexDigits { get; set; }

        /// <summary>A number with a meaning of its own, and the text to show for it while nobody is typing.</summary>
        public long? SpecialValue { get; set; }
        public string SpecialText { get; set; }

        /// <summary>Raised after the user entered another number.</summary>
        public event EventHandler ValueEntered;

        protected virtual long LowerLimit => Minimum;
        protected virtual long UpperLimit => Maximum;

        private void OnValueChanged() => ShowValue();

        protected void ShowValue() => Text = SpecialText != null && Value == SpecialValue && !IsKeyboardFocused ? SpecialText : HexDigits > 0
            ? Value.ToString("X" + HexDigits, CultureInfo.InvariantCulture)
            : Value.ToString("N0", CultureInfo.CurrentCulture);

        private bool TryParse(out long value)
        {
            string text = Text.Trim();
            if (HexDigits > 0)
            {
                if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text.Substring(2);
                return long.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
            }
            if (!long.TryParse(new string(text.Where(char.IsDigit).ToArray()), NumberStyles.None, CultureInfo.InvariantCulture, out value)) return false;
            if (Minimum < 0 && text.StartsWith("-", StringComparison.Ordinal)) value = -value;
            return true;
        }

        /// <summary>Takes over what was typed.</summary>
        public void Accept()
        {
            if (!IsReadOnly && TryParse(out long value)) Enter(value);
            ShowValue();
        }

        private void Step(int direction)
        {
            if (IsReadOnly || !IsEnabled) return;
            if (!TryParse(out long value)) value = Value;
            Enter(value + direction * Increment);
            ShowValue();
            SelectAll();
        }

        private void Enter(long value)
        {
            // What is in the ROM can be out of range, but just looking at it must not change it.
            if (value == Value) return;
            if (Multiple > 1) value -= value % Multiple;
            value = Math.Max(LowerLimit, Math.Min(UpperLimit, value));
            if (value == Value) return;
            Value = value;
            OnValueEntered();
        }

        protected virtual void OnValueEntered() => ValueEntered?.Invoke(this, EventArgs.Empty);

        private bool IsAllowed(string text) => text.All(c =>
            HexDigits > 0 ? Uri.IsHexDigit(c) : char.IsDigit(c) || c == '-' && Minimum < 0 || CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator.Contains(c));

        protected override void OnPreviewTextInput(TextCompositionEventArgs e)
        {
            if (!IsAllowed(e.Text)) e.Handled = true;
            base.OnPreviewTextInput(e);
        }

        private void OnPaste(object sender, DataObjectPastingEventArgs e)
        {
            var text = (e.DataObject.GetData(DataFormats.UnicodeText) as string)?.Trim() ?? "";
            if (HexDigits > 0 && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text.Substring(2);
            if (text.Length == 0 || !IsAllowed(text)) e.CancelCommand();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    Accept();
                    SelectAll();
                    e.Handled = true;
                    break;
                case Key.Escape:
                    ShowValue();
                    SelectAll();
                    e.Handled = true;
                    break;
                case Key.Up:
                    Step(1);
                    e.Handled = true;
                    break;
                case Key.Down:
                    Step(-1);
                    e.Handled = true;
                    break;
                case Key.Space:
                    e.Handled = true;
                    break;
            }
            base.OnPreviewKeyDown(e);
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            if (SpecialText != null) ShowValue();
            SelectAll();
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            // The first click selects everything, so that typing replaces the number.
            if (!IsKeyboardFocusWithin && e.OriginalSource is FrameworkElement source && !(source.TemplatedParent is System.Windows.Controls.Primitives.ButtonBase))
            {
                Focus();
                e.Handled = true;
            }
            base.OnPreviewMouseLeftButtonDown(e);
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            Accept();
            base.OnLostKeyboardFocus(e);
        }
    }

    /// <summary>A number in the ROM.</summary>
    public class HexNumberBox : NumberBox, IFieldControl
    {
        private readonly NumberField _field = new NumberField();
        private bool _loading;

        public HexNumberBox()
        {
            IsEnabled = FieldHost.InDesigner(this);
            _field.Loaded += (s, e) => ShowField();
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

        /// <summary>Set to false to keep the control disabled even when the field can be edited.</summary>
        public bool AllowEdit
        {
            get => _allowEdit;
            set
            {
                _allowEdit = value;
                IsEnabled = _field.IsAvailable && value;
            }
        }
        private bool _allowEdit = true;

        public bool IsAvailable => _field.IsAvailable;

        /// <summary>Raised after the field was loaded or changed.</summary>
        public event EventHandler FieldChanged;

        /// <summary>What is in the ROM, which can be more than what is shown.</summary>
        public long StoredValue => _field.IsAvailable ? _field.Value : 0;

        /// <summary>Changes the number of the ROM to the one which is shown.</summary>
        protected virtual long Decode(long stored) => stored;

        /// <summary>Changes what was entered to the number for the ROM.</summary>
        /// <param name="stored">What the ROM has until now.</param>
        protected virtual long Encode(long entered, long stored) => entered;

        protected override long UpperLimit => Math.Min(Maximum, HexConvert.MaxValue(Length));

        private void ShowField()
        {
            _loading = true;
            Value = Decode(StoredValue);
            ShowValue();
            IsEnabled = _field.IsAvailable && AllowEdit;
            _loading = false;
            FieldChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnValueEntered()
        {
            if (_loading) return;
            long value = Encode(Value, StoredValue);
            _field.Minimum = Math.Min(Minimum, value);
            _field.Maximum = Math.Max(Maximum, value);
            if (!_field.SetValue(value))
            {
                FieldHost.Report(_field);
                ShowField();
                return;
            }
            base.OnValueEntered();
            FieldChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
