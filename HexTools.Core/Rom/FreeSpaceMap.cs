using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>A block of ROM space. The address does not include the header.</summary>
    public sealed class MemoryChunk
    {
        public MemoryChunk(int address, int length)
        {
            Address = address;
            Length = length;
        }

        public int Address { get; }
        public int Length { get; }
        public override string ToString() => $"0x{Address:X6}  ({Length:N0} bytes)";
    }

    /// <summary>Long runs of 0x00 or 0xFF that look unused and can hold relocated data.</summary>
    public sealed class FreeSpaceMap
    {
        private const int MinimumRun = 0x64;

        // The first bytes of a run may still belong to the data before it.
        private const int Guard = 2;
        private readonly RomDocument _rom;

        internal FreeSpaceMap(RomDocument rom) => _rom = rom;

        /// <summary>Scans the ROM as it is now.</summary>
        public IReadOnlyList<MemoryChunk> AllFits(int size) => Find(_rom.Data, _rom.HeaderSize, size);

        /// <param name="minimumAddress">Ignores everything before this address. Runs which cross it are cut.</param>
        public static IReadOnlyList<MemoryChunk> Find(byte[] data, int headerSize, int size, int minimumAddress = 0)
        {
            var chunks = new List<MemoryChunk>();
            foreach (byte fill in new byte[] { 0x00, 0xFF })
            {
                int start = -1;
                for (int i = headerSize + minimumAddress; i <= data.Length; i++)
                {
                    if (i < data.Length && data[i] == fill)
                    {
                        if (start < 0) start = i;
                    }
                    else if (start >= 0)
                    {
                        if (i - start > MinimumRun)
                            chunks.Add(new MemoryChunk(start + Guard - headerSize, i - start - Guard));
                        start = -1;
                    }
                }
            }
            return chunks.Where(c => c.Length >= size).OrderBy(c => c.Address).ToList();
        }
    }
}
