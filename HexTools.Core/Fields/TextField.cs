using System;
using System.Linq;

namespace HexTools.Core
{
    public enum TextLengthMode
    {
        /// <summary>The first byte is the length of the text.</summary>
        LengthPrefix,
        /// <summary>The text runs until <see cref="TextField.Terminator"/>.</summary>
        Terminated
    }

    /// <summary>
    /// A block of text or raw hex. It is edited in place, so it can be shorter than the original.
    /// It can only be longer when <see cref="Relocate"/> is set.
    /// </summary>
    public sealed class TextField : RomField
    {
        public const string LineBreakSymbol = "<LINE BREAK>";
        private int _start;

        public TextLengthMode LengthMode { get; set; }
        public byte[] Terminator { get; set; } = new byte[0];

        /// <summary>Shows bytes as hex digits instead of using the text table.</summary>
        public bool IsHex { get; set; }

        /// <summary>
        /// Stores a text which is too long for its place somewhere else. Gets its bytes, without the length or the terminator.
        /// Throws <see cref="InvalidOperationException"/> when that is not possible.
        /// </summary>
        public Action<byte[]> Relocate { get; set; }

        /// <summary>The most bytes a text can have which is stored somewhere else.</summary>
        public int MaximumLength { get; set; } = int.MaxValue;

        /// <summary>The most bytes a text can have, here or somewhere else.</summary>
        public int Limit => IsHex || Relocate == null ? Capacity : Math.Max(Capacity, MaximumLength);

        /// <summary>
        /// Makes a text as long as its place. Gets the bytes and the length. Without it, the unused space is filled with zeros.
        /// <see cref="FindEnd"/> has to know how to take that away again.
        /// </summary>
        public Func<byte[], int, byte[]> Fill { get; set; }

        /// <summary>How long a text is without what <see cref="Fill"/> has added. Without it, the zeros at the end do not count.</summary>
        public Func<byte[], int> FindEnd { get; set; }

        public TextTable Table { get; set; } = TextTable.Current;
        public string Value { get; private set; } = "";

        /// <summary>Bytes available for the text.</summary>
        public int Capacity { get; private set; }

        private int _used;

        protected override void ReadValue()
        {
            _start = Address;
            if (LengthMode == TextLengthMode.LengthPrefix)
            {
                Capacity = Rom.Read(_start, 1)[0];
                _start++;
            }
            else
            {
                int end = Rom.Find(_start, Terminator);
                Capacity = end < 0 ? 0 : end - _start;
                if (end < 0) Rom.Read(_start, 1);
            }

            var bytes = Rom.Read(_start, Capacity);
            if (!IsHex) bytes = TrimPadding(bytes, 0);
            _used = bytes.Length;
            Value = IsHex ? HexConvert.ToHexString(bytes) : Table.Decode(bytes).Replace(LineBreakSymbol, Environment.NewLine);
        }

        /// <summary>Bytes the text needs, or -1 with <see cref="RomField.Error"/> set when it cannot be stored.</summary>
        public int Measure(string text)
        {
            // Some codes can be written in more than one way, but what is in the ROM certainly fits.
            if (text == Value)
            {
                Error = null;
                return _used;
            }
            var bytes = Encode(text);
            if (bytes == null) return -1;
            return IsHex ? bytes.Length : TrimPadding(bytes, 0).Length;
        }

        private byte[] TrimPadding(byte[] bytes, int minimum)
        {
            int length = bytes.Length;
            if (FindEnd != null) length = Math.Max(minimum, FindEnd(bytes));
            else while (length > minimum && bytes[length - 1] == 0) length--;
            return bytes.Take(length).ToArray();
        }

        private byte[] AddPadding(byte[] bytes)
        {
            if (bytes.Length >= Capacity) return bytes;
            if (Fill != null) bytes = Fill(bytes, Capacity);
            Array.Resize(ref bytes, Capacity);
            return bytes;
        }

        private bool ContainsEnd(byte[] bytes) =>
            Enumerable.Range(0, Math.Max(0, bytes.Length - Terminator.Length + 1)).Any(i => !Terminator.Where((b, n) => bytes[i + n] != b).Any());

        private byte[] Encode(string text)
        {
            Error = null;
            try
            {
                if (IsHex) return HexConvert.FromHexString(text);
                text = text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", LineBreakSymbol);
                var bytes = IsAvailable ? Table.Encode(text, Rom.Read(_start, _used)) : Table.Encode(text);
                if (LengthMode == TextLengthMode.Terminated && Terminator.Length > 0 && ContainsEnd(bytes))
                {
                    Error = "The text would end too early, because it contains the code for its end"
                        + (Terminator.Length > 1 && text.Contains(LineBreakSymbol + LineBreakSymbol) ? ". Two line breaks in a row do this. Put a space between them." : ".");
                    return null;
                }
                return bytes;
            }
            catch (FormatException ex)
            {
                Error = ex.Message;
                return null;
            }
        }

        /// <summary>False for text which the table does not have, or which would end the field.</summary>
        public bool CanContain(string part)
        {
            string error = Error;
            var bytes = Encode(part);
            Error = error;
            return bytes != null;
        }

        /// <summary>
        /// The same as <see cref="Preview"/>, with the unused space at the end when the text is shorter than its place.
        /// A game which only looks for the end of the text shows that space as well.
        /// </summary>
        public byte[] PreviewStored(string text)
        {
            if (text == Value && IsAvailable) return Rom.Read(_start, Capacity);
            var bytes = Preview(text);
            return bytes == null || IsHex ? bytes : AddPadding(bytes);
        }

        /// <summary>The bytes for a text which was not saved yet, or null when it cannot be stored.</summary>
        public byte[] Preview(string text)
        {
            if (text == Value && IsAvailable) return Rom.Read(_start, _used);
            string error = Error;
            var bytes = Encode(text);
            Error = error;
            return bytes;
        }

        public bool SetValue(string text)
        {
            if (!IsAvailable) return false;
            if (text == Value) return true;

            var bytes = Encode(text);
            if (bytes == null) return false;
            if (!IsHex) bytes = TrimPadding(bytes, Math.Min(Capacity, bytes.Length));
            if (bytes.Length > Capacity && bytes.Length <= Limit)
            {
                try
                {
                    Relocate(TrimPadding(bytes, 0));
                }
                catch (InvalidOperationException ex)
                {
                    Error = ex.Message;
                    return false;
                }
                // It is at another address now.
                Load();
                return true;
            }
            if (bytes.Length > Capacity)
            {
                Error = $"This needs {bytes.Length} bytes but only {Limit} are available.";
                return false;
            }
            if (IsHex && bytes.Length != Capacity)
            {
                Error = $"This has to be exactly {Capacity} bytes long.";
                return false;
            }

            bytes = AddPadding(bytes);
            if (!WriteBytes(_start, bytes)) return false;
            _used = IsHex ? bytes.Length : TrimPadding(bytes, 0).Length;
            Value = text;
            return true;
        }
    }
}
