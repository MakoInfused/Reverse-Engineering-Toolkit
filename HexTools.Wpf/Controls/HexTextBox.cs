using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>Text or hex data with a counter for the space it uses.</summary>
    public class HexTextBox : TextBox, IFieldControl
    {
        private static readonly DependencyPropertyKey UsageKey =
            DependencyProperty.RegisterReadOnly(nameof(Usage), typeof(string), typeof(HexTextBox), new PropertyMetadata(""));
        private static readonly DependencyPropertyKey ProblemKey =
            DependencyProperty.RegisterReadOnly(nameof(Problem), typeof(string), typeof(HexTextBox), new PropertyMetadata(null));
        public static readonly DependencyProperty UsageProperty = UsageKey.DependencyProperty;
        public static readonly DependencyProperty ProblemProperty = ProblemKey.DependencyProperty;

        private readonly TextField _field = new TextField();
        private bool _loading;

        public HexTextBox()
        {
            IsEnabled = FieldHost.InDesigner(this);
            _field.Loaded += (s, e) => ShowField();
        }

        public RomField Field => _field;

        /// <summary>Bytes used and available, such as "12 / 20".</summary>
        public string Usage => (string)GetValue(UsageProperty);

        /// <summary>Why the text cannot be saved as it is.</summary>
        public string Problem => (string)GetValue(ProblemProperty);

        [TypeConverter(typeof(HexIntConverter))]
        public int Offset
        {
            get => _field.Offset;
            set => _field.Offset = value;
        }

        public TextLengthMode LengthMode
        {
            get => _field.LengthMode;
            set => _field.LengthMode = value;
        }

        /// <summary>The bytes after the text, as hex digits.</summary>
        public string Terminator
        {
            get => HexConvert.ToHexString(_field.Terminator);
            set => _field.Terminator = HexConvert.FromHexString(value);
        }

        public bool IsHex
        {
            get => _field.IsHex;
            set => _field.IsHex = value;
        }

        private void ShowField()
        {
            _loading = true;
            Text = _field.IsAvailable ? _field.Value : "";
            IsEnabled = _field.IsAvailable;
            IsUndoEnabled = false;
            IsUndoEnabled = true;
            _loading = false;
            Check();
        }

        protected override void OnTextChanged(TextChangedEventArgs e)
        {
            base.OnTextChanged(e);
            if (!_loading) Check();
        }

        private void Check()
        {
            if (!_field.IsAvailable)
            {
                SetValue(UsageKey, "");
                SetValue(ProblemKey, _field.Error);
                return;
            }
            int used = _field.Measure(Text);
            bool isMoved = used > _field.Capacity && used <= _field.Limit;
            SetValue(UsageKey, used < 0 ? $"– / {_field.Capacity}" : $"{used} / {_field.Capacity}{(isMoved ? ", will be moved" : "")}");
            SetValue(ProblemKey, used < 0 ? _field.Error
                : used > _field.Limit ? $"{used - _field.Limit} bytes too long. This will not be saved."
                : IsHex && used < _field.Capacity ? $"{_field.Capacity - used} bytes missing. This will not be saved."
                : null);
        }

        /// <summary>Saves the text. Returns false when there is a <see cref="Problem"/>.</summary>
        public bool Accept()
        {
            if (!_field.IsAvailable || Text == _field.Value) return true;
            if (_field.SetValue(Text)) return true;
            FieldHost.Report(_field);
            Check();
            return false;
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape && _field.IsAvailable)
            {
                Text = _field.Value;
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && (!AcceptsReturn || Keyboard.Modifiers == ModifierKeys.Control))
            {
                Accept();
                e.Handled = true;
            }
            base.OnPreviewKeyDown(e);
        }

        protected override void OnPreviewTextInput(TextCompositionEventArgs e)
        {
            if (IsHex)
            {
                e.Handled = true;
                foreach (char c in e.Text)
                    if (Uri.IsHexDigit(c)) Overtype(char.ToUpperInvariant(c));
            }
            base.OnPreviewTextInput(e);
        }

        // The length of hex data is fixed, so typing replaces.
        private void Overtype(char c)
        {
            int position = SelectionStart;
            if (position >= Text.Length) return;
            Text = Text.Remove(position, 1).Insert(position, c.ToString());
            SelectionStart = position + 1;
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            Accept();
            base.OnLostKeyboardFocus(e);
        }
    }
}
