using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HexTools.Core
{
    /// <summary>Where the parts of an <see cref="AddressTable"/> are. All addresses are headerless file offsets.</summary>
    public sealed class AddressTableLayout
    {
        /// <summary>The mark, and the version right behind it.</summary>
        public int Header { get; set; }
        public string Signature { get; set; }

        /// <summary>The list of the modules, up to <see cref="Content"/>.</summary>
        public int ModuleList { get; set; }

        /// <summary>The modules themselves, up to <see cref="End"/>.</summary>
        public int Content { get; set; }
        public int End { get; set; }
    }

    /// <summary>Something which was moved: where it was at first, and everything which holds it now.</summary>
    public sealed class AddressEntry
    {
        /// <summary>For data whose first place is not known.</summary>
        public const int Unknown = 0xFFFFFF;

        public int Original { get; set; }

        /// <summary>The newest one is first.</summary>
        public List<MemoryChunk> Blocks { get; } = new List<MemoryChunk>();
    }

    /// <summary>
    /// A table in the ROM of everything which was moved, so that it can be found again by any copy of an editor.
    /// It has a mark, a list of modules, and for each module a list with a variable number of addresses for every entry.
    /// </summary>
    public sealed class AddressTable
    {
        public const byte Version = 1;

        /// <summary>For the bytes which are not used. It is not 0x00 or 0xFF, so that nobody takes them for free space.</summary>
        public const byte Filler = 0x5A;
        private const int ModuleLength = 4, MaximumBlocks = 0xFF;

        private readonly SortedDictionary<int, List<AddressEntry>> _modules = new SortedDictionary<int, List<AddressEntry>>();

        public IEnumerable<KeyValuePair<int, List<AddressEntry>>> Modules => _modules;
        public IEnumerable<AddressEntry> Entries => _modules.Values.SelectMany(m => m);
        public IEnumerable<MemoryChunk> Blocks => Entries.SelectMany(e => e.Blocks);

        public MemoryChunk Find(int address) => Blocks.FirstOrDefault(b => b.Address == address);

        /// <summary>Adds a new place for something.</summary>
        /// <param name="from">Where it is until now. When that is in the table already, the entry gets another address.</param>
        /// <param name="original">Where it was at first, for a new entry.</param>
        public void Add(int module, int from, int original, MemoryChunk block)
        {
            if (!_modules.TryGetValue(module, out var entries)) _modules.Add(module, entries = new List<AddressEntry>());
            var entry = entries.FirstOrDefault(e => e.Blocks.Any(b => b.Address == from));
            if (entry == null && original != AddressEntry.Unknown) entry = entries.FirstOrDefault(e => e.Original == original);
            if (entry == null || entry.Blocks.Count == MaximumBlocks) entries.Add(entry = new AddressEntry { Original = original });
            entry.Blocks.Insert(0, block);
        }

        /// <param name="only">The module, or -1 for all of them.</param>
        public void Remove(int address, int only = -1)
        {
            foreach (var module in _modules.Where(m => only < 0 || m.Key == only).ToList())
            {
                foreach (var entry in module.Value) entry.Blocks.RemoveAll(b => b.Address == address);
                module.Value.RemoveAll(e => e.Blocks.Count == 0);
                if (module.Value.Count == 0) _modules.Remove(module.Key);
            }
        }

        /// <returns>The version of the table in the ROM, or 0 when there is none.</returns>
        public static int FindVersion(byte[] data, int headerSize, AddressTableLayout layout)
        {
            var mark = Encoding.ASCII.GetBytes(layout.Signature);
            int at = headerSize + layout.Header;
            return at + mark.Length >= data.Length || mark.Where((b, i) => data[at + i] != b).Any() ? 0 : data[at + mark.Length];
        }

        /// <returns>Null when there is no table, or when it is damaged or from another version.</returns>
        public static AddressTable Read(byte[] data, int headerSize, AddressTableLayout layout)
        {
            if (FindVersion(data, headerSize, layout) != Version || headerSize + layout.End > data.Length) return null;
            var table = new AddressTable();
            int end = headerSize + layout.End;
            for (int at = headerSize + layout.ModuleList; ; at += ModuleLength)
            {
                if (at + 2 > headerSize + layout.Content) return null;
                if (data[at] == 0xFF && data[at + 1] == 0xFF) return table;
                int id = data[at], content = headerSize + Number(data, at + 1);
                if (content < headerSize + layout.Content || content + 3 > end || data[content] != id || table._modules.ContainsKey(id)) return null;
                var entries = new List<AddressEntry>();
                int count = data[content + 1] | data[content + 2] << 8, position = content + 3;
                for (int i = 0; i < count; i++)
                {
                    if (position + 4 > end) return null;
                    var entry = new AddressEntry { Original = Number(data, position) };
                    int blocks = data[position + 3];
                    position += 4;
                    if (position + blocks * 6 > end) return null;
                    for (int n = 0; n < blocks; n++, position += 6) entry.Blocks.Add(new MemoryChunk(Number(data, position), Number(data, position + 3)));
                    entries.Add(entry);
                }
                table._modules.Add(id, entries);
            }
        }

        /// <summary>Writes everything from the mark to the end of the content.</summary>
        public void Write(byte[] data, int headerSize, AddressTableLayout layout)
        {
            var bytes = ToBytes(layout);
            Buffer.BlockCopy(bytes, 0, data, headerSize + layout.Header, bytes.Length);
        }

        public byte[] ToBytes(AddressTableLayout layout)
        {
            var bytes = Enumerable.Repeat(Filler, layout.End - layout.Header).ToArray();
            var mark = Encoding.ASCII.GetBytes(layout.Signature);
            mark.CopyTo(bytes, 0);
            bytes[mark.Length] = Version;

            int list = layout.ModuleList - layout.Header, listEnd = layout.Content - layout.Header, position = listEnd;
            foreach (var module in _modules)
            {
                var content = new List<byte> { (byte)module.Key, (byte)module.Value.Count, (byte)(module.Value.Count >> 8) };
                foreach (var entry in module.Value)
                {
                    content.AddRange(Long(entry.Original));
                    content.Add((byte)entry.Blocks.Count);
                    foreach (var block in entry.Blocks) content.AddRange(Long(block.Address).Concat(Long(block.Length)));
                }
                if (list + ModuleLength + 2 > listEnd || position + content.Count > bytes.Length || module.Value.Count > 0xFFFF)
                    throw new InvalidOperationException("The table of the moved addresses is full.");
                bytes[list] = (byte)module.Key;
                Long(layout.Header + position).CopyTo(bytes, list + 1);
                list += ModuleLength;
                content.CopyTo(bytes, position);
                position += content.Count;
            }
            bytes[list] = bytes[list + 1] = 0xFF;
            return bytes;
        }

        private static byte[] Long(int value) => HexConvert.WriteNumber(value, 3, Endian.Little);
        private static int Number(byte[] data, int at) => data[at] | data[at + 1] << 8 | data[at + 2] << 16;
    }
}
