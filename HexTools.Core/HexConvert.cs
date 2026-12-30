using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HexTools.Core
{
    /// <summary>Conversions between text, numbers, bytes and SNES addresses.</summary>
    public static class HexConvert
    {
        /// <summary>Parses "&amp;H1F", "0x1F" or a decimal number. Empty text is 0.</summary>
        public static int ToInt(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            text = text.Trim();
            if (text.StartsWith("&H", StringComparison.OrdinalIgnoreCase) || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return Convert.ToInt32(text.Substring(2), 16);
            return int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }

        public static string ToAddress(int value, int digits = 6) => "0x" + value.ToString("X" + digits, CultureInfo.InvariantCulture);

        public static string ToHexString(byte[] bytes, int maximum = int.MaxValue)
        {
            var text = new StringBuilder();
            foreach (byte b in bytes.Take(maximum)) text.Append(b.ToString("X2", CultureInfo.InvariantCulture));
            if (bytes.Length > maximum) text.Append($"… ({bytes.Length:N0} bytes)");
            return text.ToString();
        }

        public static string ToHexString(byte[] bytes, string separator) => string.Join(separator, bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

        public static byte[] FromHexString(string text)
        {
            text = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
            if (text.Length % 2 != 0) throw new FormatException("Hex data needs two digits for every byte.");
            var bytes = new byte[text.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = byte.Parse(text.Substring(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            return bytes;
        }

        public static long ReadNumber(byte[] bytes, Endian endian)
        {
            long value = 0;
            for (int i = 0; i < bytes.Length; i++)
                value = value << 8 | bytes[endian == Endian.Big ? i : bytes.Length - 1 - i];
            return value;
        }

        public static byte[] WriteNumber(long value, int length, Endian endian)
        {
            if (value < 0 || value > MaxValue(length))
                throw new ArgumentOutOfRangeException(nameof(value), $"{value:N0} does not fit into {length} byte(s).");
            var bytes = new byte[length];
            for (int i = 0; i < length; i++)
                bytes[endian == Endian.Little ? i : length - 1 - i] = (byte)(value >> (8 * i));
            return bytes;
        }

        public static long MaxValue(int length) => length >= 8 ? long.MaxValue : (1L << (8 * length)) - 1;

        /// <summary>Headerless PC offset to a LoROM address.</summary>
        public static int PcToSnes(int offset) => ((offset & 0x7F8000) << 1) + 0x8000 + (offset & 0x7FFF);

        /// <summary>LoROM address to a headerless PC offset. RAM and reserved addresses return 0.</summary>
        public static int SnesToPc(int address) =>
            (address & 0xFFFF) < 0x8000 ? 0 : ((address & 0x7F0000) >> 1) + (address & 0x7FFF);

        public static int ConvertAddress(int offset, AddressFormat format, int index)
        {
            switch (format)
            {
                case AddressFormat.Index: return index;
                case AddressFormat.PC: return SnesToPc(offset);
                case AddressFormat.SnesLoRom: return PcToSnes(offset);
                default: return offset;
            }
        }
    }
}
