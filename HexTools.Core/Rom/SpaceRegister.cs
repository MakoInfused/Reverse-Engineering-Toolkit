using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>
    /// A list of blocks, which is stored in the ROM itself. Empty space can only be recognized by its content, but data can look empty too.
    /// Whatever is in this list belongs to something, and can be given back when it is not needed anymore.
    /// </summary>
    public static class SpaceRegister
    {
        // "HEXSPACE", a 16 bit count, and for every block a 24 bit address and a 24 bit length.
        private static readonly byte[] Mark = { 0x48, 0x45, 0x58, 0x53, 0x50, 0x41, 0x43, 0x45 };
        private const int HeadLength = 10, EntryLength = 6;

        /// <param name="address">Headerless offset of the list.</param>
        /// <returns>Headerless blocks, ordered by their address.</returns>
        public static List<MemoryChunk> Read(byte[] data, int headerSize, int address)
        {
            var blocks = new List<MemoryChunk>();
            int at = headerSize + address;
            if (at + HeadLength > data.Length || Mark.Where((b, i) => data[at + i] != b).Any()) return blocks;
            int count = data[at + 8] | data[at + 9] << 8;
            for (at += HeadLength; count > 0 && at + EntryLength <= data.Length; count--, at += EntryLength)
                blocks.Add(new MemoryChunk(Number(data, at), Number(data, at + 3)));
            return blocks;
        }

        /// <param name="size">The space for the list in bytes.</param>
        public static void Write(byte[] data, int headerSize, int address, int size, IEnumerable<MemoryChunk> blocks)
        {
            var list = blocks.OrderBy(b => b.Address).ToList();
            if (HeadLength + list.Count * EntryLength > size) throw new InvalidOperationException("There are too many blocks in the storage.");
            int before = Read(data, headerSize, address).Count, at = headerSize + address;
            Array.Clear(data, at, before == 0 ? 0 : HeadLength + before * EntryLength);
            if (list.Count == 0) return;
            Mark.CopyTo(data, at);
            data[at + 8] = (byte)list.Count;
            data[at + 9] = (byte)(list.Count >> 8);
            at += HeadLength;
            foreach (var block in list)
            {
                HexConvert.WriteNumber(block.Address, 3, Endian.Little).CopyTo(data, at);
                HexConvert.WriteNumber(block.Length, 3, Endian.Little).CopyTo(data, at + 3);
                at += EntryLength;
            }
        }

        /// <summary>What is left of some space without the blocks.</summary>
        public static List<MemoryChunk> Remove(IEnumerable<MemoryChunk> space, IEnumerable<MemoryChunk> blocks)
        {
            var rest = space.ToList();
            foreach (var block in blocks)
                rest = rest.SelectMany(s =>
                {
                    int end = s.Address + s.Length, blockEnd = block.Address + block.Length;
                    if (blockEnd <= s.Address || block.Address >= end) return new[] { s };
                    return new[] { new MemoryChunk(s.Address, block.Address - s.Address), new MemoryChunk(blockEnd, end - blockEnd) }.Where(c => c.Length > 0);
                }).ToList();
            return rest;
        }

        private static int Number(byte[] data, int at) => data[at] | data[at + 1] << 8 | data[at + 2] << 16;
    }
}
