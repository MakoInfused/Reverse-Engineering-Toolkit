using System.ComponentModel;
using System.Windows.Controls;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>
    /// Moves the offsets of everything inside. Has no looks of its own, so it can go around any layout.
    /// See <see cref="OffsetScope"/> for the meaning of the properties.
    /// </summary>
    public class HexScope : Decorator
    {
        [TypeConverter(typeof(HexIntConverter))] public int Offset { get; set; }
        [TypeConverter(typeof(HexIntConverter))] public int Stride { get; set; }
        public int BitStride { get; set; }
        [TypeConverter(typeof(HexIntConverter))] public int PointerTable { get; set; }
        public int PointerLength { get; set; } = 2;
        public byte PointerBank { get; set; }
        public AddressFormat PointerFormat { get; set; } = AddressFormat.PC;
        public string Definition { get; set; }

        /// <summary>Can be changed for data which is not always at the same place.</summary>
        protected virtual int FindOffset() => Offset;

        internal OffsetScope CreateScope() => new OffsetScope
        {
            Offset = FindOffset(),
            Stride = Stride,
            BitStride = BitStride,
            PointerTable = PointerTable,
            PointerLength = PointerLength,
            PointerBank = PointerBank,
            PointerFormat = PointerFormat,
            Definition = Definition
        };
    }
}
