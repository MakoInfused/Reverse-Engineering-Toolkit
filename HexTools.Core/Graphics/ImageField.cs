using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>A rectangle of 8x8 tiles on the sheet and where it goes in the picture. All numbers are in tiles.</summary>
    public sealed class SpritePart
    {
        public int SourceX { get; set; }
        public int SourceY { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
    }

    /// <summary>New graphics which are larger than the space of the original.</summary>
    public sealed class ImageConflict
    {
        internal ImageConflict() { }

        public ImageConflict(int address, int originalLength, byte[] data)
        {
            Address = address;
            OriginalLength = originalLength;
            Data = data;
        }

        /// <summary>File offset of the original, header included.</summary>
        public int Address { get; internal set; }
        public int OriginalLength { get; internal set; }
        public byte[] Data { get; internal set; }
    }

    /// <summary>Tile graphics, compressed or not, with a preview palette.</summary>
    public sealed class ImageField : RomField
    {
        private const int Tile = 8;
        private List<CompressedBlock> _blocks = new List<CompressedBlock>();

        /// <summary>How the graphics are compressed. Null when they are not.</summary>
        public ITileCompression Compression { get; set; }
        public TileEncoding Encoding { get; set; } = TileEncoding.Planar4Bpp;

        /// <summary>Reads only one compressed block instead of everything that follows.</summary>
        public bool Single { get; set; } = true;

        /// <summary>
        /// Can return where the compressed blocks of the sheet are, when more is known about them than that they follow each other.
        /// Gets the headerless offset of the sheet and returns headerless offsets, or null to read what is there.
        /// The sheet is then as high as it has to be.
        /// </summary>
        public Func<int, IReadOnlyList<int>> FindBlocks { get; set; }

        /// <summary>
        /// Can return a reason why a range must not be changed, for example because there is program code in it.
        /// Gets the headerless offset and the length.
        /// </summary>
        public Func<int, int, string> Protection { get; set; }

        /// <summary>
        /// Stores changed tiles in another way than in their old place. Gets the tiles without compression, for graphics which are a single block.
        /// An <see cref="InvalidOperationException"/> says why it is not possible.
        /// </summary>
        public Action<byte[]> Store { get; set; }

        /// <summary>Height of the tile sheet in pixels.</summary>
        public int SheetHeight { get; set; } = 16;
        private int _height;

        /// <summary>When set, the picture is put together from these parts. Otherwise it is the whole sheet.</summary>
        public IList<SpritePart> Parts { get; } = new List<SpritePart>();

        /// <summary>Headerless offset of the preview palette, 0 for shades of grey.</summary>
        public int PaletteOffset { get; set; }

        public IndexedImage Sheet { get; private set; }
        public IndexedImage Image { get; private set; }
        public Rgb[] Palette { get; private set; } = new Rgb[0];

        /// <summary>Headerless offsets of the compressed blocks which were found.</summary>
        public IReadOnlyList<int> BlockOffsets => _blocks.Select(b => Address - Rom.HeaderSize + b.Offset).ToList();

        /// <summary>
        /// Finds what is stored at a pixel of the sheet and returns its headerless offset, or -1. With a compression, only the start of the block can be found.
        /// </summary>
        /// <param name="tile">Returns the start of the tile, instead of the byte with the row of the pixel.</param>
        public int FindOffset(int x, int y, bool tile)
        {
            if (Sheet == null || Parts.Count > 0 || x < 0 || y < 0 || x >= Sheet.Width || y >= Sheet.Height) return -1;
            int position = tile ? TileCodec.FindTile(x, y, Encoding) : TileCodec.FindByte(x, y, Encoding), start = Address - Rom.HeaderSize;
            if (Compression == null) return Address + position < Rom.Length ? start + position : -1;
            foreach (var block in _blocks)
            {
                if (position < block.Data.Length) return start + block.Offset;
                position -= block.Data.Length;
            }
            return -1;
        }

        protected override void ReadValue()
        {
            _blocks.Clear();
            Sheet = Image = null;
            Palette = ReadPalette();
            _height = SheetHeight;

            int length = TileBytes;
            byte[] tiles;
            if (Compression != null)
            {
                Rom.Read(Address, 2);
                var offsets = FindBlocks?.Invoke(Address - Rom.HeaderSize);
                _blocks = offsets == null ? Compression.Decompress(Rom.Data, Address, length, Single) : offsets
                    .Where(offset => offset >= 0 && Rom.HeaderSize + offset + 2 <= Rom.Length)
                    .Select(offset => Compression.Decompress(Rom.Data, Rom.HeaderSize + offset, 1, true).FirstOrDefault()?.MovedTo(Rom.HeaderSize + offset - Address))
                    .Where(block => block != null).ToList();
                tiles = _blocks.SelectMany(b => b.Data).ToArray();
                if (offsets != null)
                {
                    int row = TileCodec.SheetWidth / Tile * TileCodec.BytesPerTile(Encoding);
                    _height = Math.Max(1, (tiles.Length + row - 1) / row) * Tile;
                }
                if (_blocks.Count == 0) Error = "There are no compressed graphics at this address.";
            }
            else
            {
                tiles = Rom.Read(Address, Math.Min(length, Math.Max(0, Rom.Length - Address)));
            }
            Sheet = TileCodec.Decode(tiles, _height, Encoding);
            Image = Parts.Count == 0 ? Sheet : Assemble();
        }

        private int TileBytes => TileCodec.SheetWidth / Tile * ((_height + Tile - 1) / Tile) * TileCodec.BytesPerTile(Encoding);

        private Rgb[] ReadPalette()
        {
            int colors = TileCodec.Colors(Encoding);
            var palette = new Rgb[colors];
            for (int i = 0; i < colors; i++)
            {
                if (PaletteOffset != 0)
                    palette[i] = Rgb.FromSnes((ushort)HexConvert.ReadNumber(Rom.Read(Rom.HeaderSize + PaletteOffset + i * 2, 2), Endian.Little));
                else
                {
                    byte shade = (byte)(i * 255 / (colors - 1));
                    palette[i] = i == 0 ? new Rgb(255, 0, 255) : new Rgb(shade, shade, shade);
                }
            }
            return palette;
        }

        private IndexedImage Assemble()
        {
            var image = new IndexedImage(Parts.Max(p => p.X + p.Width) * Tile, Parts.Max(p => p.Y + p.Height) * Tile);
            foreach (var part in Parts)
                Sheet.CopyTo(image, part.SourceX * Tile, part.SourceY * Tile, part.Width * Tile, part.Height * Tile, part.X * Tile, part.Y * Tile);
            return image;
        }

        /// <summary>
        /// Replaces the picture. Returns false with <see cref="RomField.Error"/> set when it was refused.
        /// When the new data does not fit, nothing is written and <paramref name="conflict"/> is set.
        /// </summary>
        public bool Import(IndexedImage image, out ImageConflict conflict)
        {
            conflict = null;
            if (!IsAvailable || Image == null) return false;
            if (image.Width != Image.Width || image.Height != Image.Height)
            {
                Error = $"The image has to be {Image.Width} x {Image.Height} pixels, like the one it replaces.";
                return false;
            }
            int colors = TileCodec.Colors(Encoding);
            if (image.Pixels.Any(p => p >= colors))
            {
                Error = $"The image uses more than {colors} colors.";
                return false;
            }

            var sheet = image;
            if (Parts.Count > 0)
            {
                sheet = Sheet.Clone();
                foreach (var part in Parts)
                    image.CopyTo(sheet, part.X * Tile, part.Y * Tile, part.Width * Tile, part.Height * Tile, part.SourceX * Tile, part.SourceY * Tile);
            }

            if (Compression == null)
            {
                int length = Math.Min(TileBytes, Rom.Length - Address);
                return Finish(() => Rom.Write(this, Address, TileCodec.Encode(sheet, length, Encoding)));
            }
            return ImportBlocks(sheet, out conflict);
        }

        private bool ImportBlocks(IndexedImage sheet, out ImageConflict conflict)
        {
            conflict = null;
            if (_blocks.Count == 0) return false;

            // Every block keeps its own place, so only the ones that changed are written.
            int total = _blocks.Sum(b => b.Data.Length), visible = Math.Min(total, TileBytes);
            var tiles = TileCodec.Encode(sheet, visible, Encoding);
            var writes = new List<KeyValuePair<int, byte[]>>();
            int position = 0;
            foreach (var block in _blocks)
            {
                var data = (byte[])block.Data.Clone();
                int count = Math.Min(data.Length, visible - position);
                // A tile which is only partly inside of the sheet stays as it was.
                count -= count % TileCodec.BytesPerTile(Encoding);
                if (count > 0) Buffer.BlockCopy(tiles, position, data, 0, count);
                position += block.Data.Length;
                if (RomDocument.BytesEqual(data, block.Data)) continue;

                string reason = Protection?.Invoke(Address - Rom.HeaderSize + block.Offset, block.CompressedLength);
                if (reason != null)
                {
                    Error = reason;
                    return false;
                }
                if (Store != null && _blocks.Count == 1)
                {
                    try { return Finish(() => Store(data)); }
                    catch (InvalidOperationException ex)
                    {
                        Error = ex.Message;
                        return false;
                    }
                }
                var packed = Compression.Compress(data);
                if (packed.Length > block.CompressedLength)
                {
                    conflict = new ImageConflict { Address = Address + block.Offset, OriginalLength = block.CompressedLength, Data = packed };
                    Error = $"The compressed image needs {packed.Length:N0} bytes, but there are only {block.CompressedLength:N0}.";
                    return false;
                }
                Array.Resize(ref packed, block.CompressedLength);
                writes.Add(new KeyValuePair<int, byte[]>(Address + block.Offset, packed));
            }
            return Finish(() => Rom.Group(this, rom =>
            {
                foreach (var write in writes) rom.Write(this, write.Key, write.Value);
            }));
        }

        private bool Finish(Action write)
        {
            write();
            Load();
            return true;
        }
    }

    /// <summary>A table of pointers with banks which has to follow when data is moved.</summary>
    public sealed class PointerTable
    {
        /// <summary>Headerless offset.</summary>
        public int Offset { get; set; }
        public int Count { get; set; }
        public int PointerLength { get; set; } = 3;
    }

    public static class Relocation
    {
        /// <summary>Moves data to free space and updates every pointer to it, as one undo step. Returns the number of pointers.</summary>
        public static int Move(RomDocument rom, IChangeSource source, ImageConflict conflict, MemoryChunk target, PointerTable table)
        {
            if (conflict.Data.Length > target.Length) throw new InvalidOperationException("The selected space is too small.");
            int oldPointer = rom.Layout.ToAddress(conflict.Address - rom.HeaderSize);
            int newPointer = rom.Layout.ToAddress(target.Address);
            if (target.Address + conflict.Data.Length > rom.Layout.FindBankEnd(target.Address))
                throw new InvalidOperationException("The selected space crosses a bank, which the game cannot read.");

            var pointers = Enumerable.Range(0, table.Count)
                .Select(i => rom.HeaderSize + table.Offset + i * table.PointerLength)
                .Where(at => HexConvert.ReadNumber(rom.Read(at, table.PointerLength), Endian.Little) == oldPointer)
                .ToList();
            if (pointers.Count == 0) throw new InvalidOperationException("Nothing in the game points to this image, so it cannot be moved.");

            rom.Group(source, r =>
            {
                r.Write(source, conflict.Address, new byte[conflict.OriginalLength]);
                r.Write(source, rom.HeaderSize + target.Address, conflict.Data);
                foreach (int at in pointers) r.Write(source, at, HexConvert.WriteNumber(newPointer, table.PointerLength, Endian.Little));
            });
            return pointers.Count;
        }

        /// <summary>Free space that can hold the data without crossing a bank.</summary>
        /// <param name="minimumAddress">Ignores everything before this address.</param>
        public static IReadOnlyList<MemoryChunk> Candidates(RomDocument rom, int size, int minimumAddress = 0) =>
            Candidates(rom.Data, rom.HeaderSize, rom.Layout, size, minimumAddress);

        public static IReadOnlyList<MemoryChunk> Candidates(byte[] data, int headerSize, BankLayout layout, int size, int minimumAddress = 0)
        {
            var result = new List<MemoryChunk>();
            foreach (var chunk in FreeSpaceMap.Find(data, headerSize, size, minimumAddress))
            {
                int address = chunk.Address, end = chunk.Address + chunk.Length;
                while (address < end)
                {
                    int bankEnd = Math.Min(layout.FindBankEnd(address), end);
                    if (layout.Limit > 0 && address >= layout.Limit) break;
                    if (bankEnd - address >= size) result.Add(new MemoryChunk(address, bankEnd - address));
                    address = bankEnd;
                }
            }
            return result;
        }
    }
}
