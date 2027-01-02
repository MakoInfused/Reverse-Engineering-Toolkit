using System;
using System.Collections.Generic;

namespace HexTools.Core
{
    /// <summary>The list that decides which record the fields are showing.</summary>
    public interface IRecordSelector
    {
        /// <summary>Selected record, or -1.</summary>
        int RecordIndex { get; }

        /// <summary>Offset of the selected record itself, or 0 when records are laid out by index.</summary>
        int RecordOffset { get; }

        string RecordName { get; }
    }

    /// <summary>
    /// A block of record data. Scopes nest: the address of a field is the header, plus every enclosing scope, plus its own offset.
    /// </summary>
    public sealed class OffsetScope
    {
        public OffsetScope Parent { get; set; }

        /// <summary>Fixed distance added to everything inside.</summary>
        public int Offset { get; set; }

        /// <summary>Bytes per record. When 0 the offset of the selected record is used instead.</summary>
        public int Stride { get; set; }

        /// <summary>Bits per record, for flags that are packed over several records.</summary>
        public int BitStride { get; set; }

        /// <summary>When set, the address is read from a pointer table at this offset with one entry per record.</summary>
        public int PointerTable { get; set; }
        public int PointerLength { get; set; } = 2;
        public byte PointerBank { get; set; }

        /// <summary>PC converts the pointer with the layout of the ROM; any other format uses it as it is.</summary>
        public AddressFormat PointerFormat { get; set; } = AddressFormat.PC;

        /// <summary>When set, the offset comes from the "Table" of this definition file.</summary>
        public string Definition { get; set; }

        internal int Resolve(RomDocument rom, int record, bool hasSelector, int bitOrder)
        {
            int offset = Offset;

            if (!string.IsNullOrEmpty(Definition))
                offset += DefinitionCatalog.Get(Definition).TableOffset;
            else if (PointerTable != 0)
                offset += ReadPointer(rom, record);

            if (hasSelector && PointerTable == 0)
            {
                offset += record * Stride;
                if (bitOrder >= 0) offset += (bitOrder + record) * BitStride / 8;
            }
            return offset;
        }

        private int ReadPointer(RomDocument rom, int record)
        {
            var bytes = rom.Read(rom.HeaderSize + PointerTable + record * Stride, PointerLength);
            int address = PointerBank << (8 * PointerLength) | (int)HexConvert.ReadNumber(bytes, Endian.Little);
            return PointerFormat == AddressFormat.PC ? rom.Layout.FromAddress(address) : address;
        }
    }

    /// <summary>Where a field sits: its scopes, the record list and names for the history.</summary>
    public sealed class FieldContext
    {
        public RomDocument Rom { get; set; } = RomDocument.Current;
        public OffsetScope Scope { get; set; }
        public IRecordSelector Selector { get; set; }
        public string Page { get; set; } = "";

        public bool IsReady => Rom.IsOpen && (Selector == null || Selector.RecordIndex >= 0);
        internal int Record => Selector?.RecordIndex ?? 0;

        public string OwnerName
        {
            get
            {
                string record = Selector?.RecordName;
                return string.IsNullOrEmpty(record) ? Page : $"{Page} - {record}";
            }
        }

        private IEnumerable<OffsetScope> Scopes()
        {
            for (var scope = Scope; scope != null; scope = scope.Parent) yield return scope;
        }

        /// <summary>File offset of the scopes, header included.</summary>
        internal int BaseAddress(int bitOrder = -1)
        {
            int address = Rom.HeaderSize;
            foreach (var scope in Scopes()) address += scope.Resolve(Rom, Record, Selector != null, bitOrder);
            return address;
        }

        /// <summary>File offset of a field, header included.</summary>
        public int Address(int fieldOffset, int bitOrder = -1)
        {
            int address = BaseAddress(bitOrder) + fieldOffset;
            bool indexed = false;
            foreach (var scope in Scopes()) indexed |= scope.Stride > 0;
            if (!indexed && Selector != null) address += Selector.RecordOffset;
            return address;
        }

        /// <summary>Bit number within the byte for packed flags.</summary>
        internal int BitIndex(int order)
        {
            int bit = 0;
            foreach (var scope in Scopes()) bit += (Record + order) * scope.BitStride % 8;
            return bit;
        }
    }
}
