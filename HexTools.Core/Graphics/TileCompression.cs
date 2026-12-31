using System.Collections.Generic;

namespace HexTools.Core
{
    /// <summary>A compressed block found in the ROM.</summary>
    public sealed class CompressedBlock
    {
        public CompressedBlock(int offset, int compressedLength, byte[] data)
        {
            Offset = offset;
            CompressedLength = compressedLength;
            Data = data;
        }

        /// <summary>Start of the block, relative to the data which was passed in.</summary>
        public int Offset { get; }

        /// <summary>Compressed size, including the header.</summary>
        public int CompressedLength { get; }

        /// <summary>Tile data.</summary>
        public byte[] Data { get; }

        /// <summary>The same block with another <see cref="Offset"/>, for example an address in the ROM.</summary>
        public CompressedBlock MovedTo(int offset) => new CompressedBlock(offset, CompressedLength, Data);
    }

    /// <summary>How a game compresses its graphics. Every game has its own way, so the program which uses this library brings it.</summary>
    public interface ITileCompression
    {
        /// <summary>Decompresses the blocks which follow each other from <paramref name="offset"/> on.</summary>
        /// <param name="maximumOutput">Stops when this many bytes were decompressed.</param>
        /// <param name="single">Stops after the first block.</param>
        List<CompressedBlock> Decompress(byte[] data, int offset, int maximumOutput, bool single);

        /// <summary>Compresses tiles to one block.</summary>
        byte[] Compress(byte[] tiles);
    }

    /// <summary>The compressions which can be chosen where somebody looks for graphics. The program adds the ones of its game.</summary>
    public static class TileCompressions
    {
        private static readonly List<KeyValuePair<string, ITileCompression>> Items = new List<KeyValuePair<string, ITileCompression>> { new KeyValuePair<string, ITileCompression>("None", null) };

        /// <summary>By name. The first one is null and stands for graphics without compression.</summary>
        public static IReadOnlyList<KeyValuePair<string, ITileCompression>> All => Items;

        public static void Register(string name, ITileCompression compression)
        {
            Items.RemoveAll(i => i.Key == name);
            Items.Add(new KeyValuePair<string, ITileCompression>(name, compression));
        }
    }
}
