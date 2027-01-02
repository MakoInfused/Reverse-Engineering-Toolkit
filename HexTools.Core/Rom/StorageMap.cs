using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    public enum StorageState
    {
        Used,

        /// <summary>It looks empty, or nothing known needs it, but nobody can be sure.</summary>
        MaybeFree,
        Free
    }

    /// <summary>A part of a ROM with one meaning. Addresses are without the header of the file.</summary>
    public sealed class StorageRegion
    {
        public int Address { get; set; }
        public int Length { get; set; }
        public int End => Address + Length;
        public StorageState State { get; set; }

        /// <summary>A key of the editor for data of the same type, such as graphics.</summary>
        public string Kind { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }

        /// <summary>Goes to the page where it can be changed. Null when there is none.</summary>
        public Action Open { get; set; }
    }

    /// <summary>Puts everything which is known about a ROM into one list without gaps.</summary>
    public static class StorageMap
    {
        /// <param name="length">Size of the ROM without the header of the file.</param>
        /// <param name="known">What is known, from the least to the most exact. Later ones cover the ones before them.</param>
        /// <param name="describe">Turns a gap into regions.</param>
        /// <returns>Regions which follow each other, from the start of the ROM to its end.</returns>
        public static List<StorageRegion> Create(int length, IEnumerable<StorageRegion> known, Func<MemoryChunk, IEnumerable<StorageRegion>> describe)
        {
            // Sorted by the address and never on top of each other.
            var parts = new SortedList<int, StorageRegion>();
            foreach (var region in known.Where(r => r.Length > 0 && r.Address >= 0 && r.Address < length))
            {
                int end = Math.Min(length, region.End);
                foreach (var old in FindOverlaps(parts, region.Address, end))
                {
                    parts.Remove(old.Address);
                    if (old.Address < region.Address) parts.Add(old.Address, Cut(old, old.Address, region.Address));
                    if (old.End > end) parts.Add(end, Cut(old, end, old.End));
                }
                parts.Add(region.Address, Cut(region, region.Address, end));
            }

            var result = new List<StorageRegion>();
            int at = 0;
            foreach (var part in parts.Values)
            {
                if (part.Address > at) result.AddRange(describe(new MemoryChunk(at, part.Address - at)));
                result.Add(part);
                at = part.End;
            }
            if (at < length) result.AddRange(describe(new MemoryChunk(at, length - at)));
            return result;
        }

        /// <summary>The number of the region with this address, or -1.</summary>
        public static int Find(IReadOnlyList<StorageRegion> regions, int address)
        {
            int low = 0, high = regions.Count - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (address < regions[middle].Address) high = middle - 1;
                else if (address >= regions[middle].End) low = middle + 1;
                else return middle;
            }
            return -1;
        }

        private static List<StorageRegion> FindOverlaps(SortedList<int, StorageRegion> parts, int start, int end)
        {
            var keys = parts.Keys;
            int low = 0, high = keys.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (keys[middle] < start) low = middle + 1;
                else high = middle;
            }
            var result = new List<StorageRegion>();
            if (low > 0 && parts.Values[low - 1].End > start) result.Add(parts.Values[low - 1]);
            for (; low < keys.Count && keys[low] < end; low++) result.Add(parts.Values[low]);
            return result;
        }

        private static StorageRegion Cut(StorageRegion region, int start, int end) => new StorageRegion
        {
            Address = start, Length = end - start, State = region.State, Kind = region.Kind, Name = region.Name, Description = region.Description, Open = region.Open
        };
    }
}
