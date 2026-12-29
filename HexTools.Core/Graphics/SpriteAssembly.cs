using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>One hardware sprite: a tile, where it goes, and its attribute byte (vhoopppN).</summary>
    public sealed class SpritePiece
    {
        public int X { get; set; }
        public int Y { get; set; }

        /// <summary>The number of the tile, including the ninth bit of the attributes.</summary>
        public int Tile { get; set; }

        /// <summary>The attribute byte without the ninth bit of the tile number.</summary>
        public int Attributes { get; set; } = 0x30;

        public bool FlipX
        {
            get => (Attributes & 0x40) != 0;
            set => Attributes = value ? Attributes | 0x40 : Attributes & ~0x40;
        }

        public bool FlipY
        {
            get => (Attributes & 0x80) != 0;
            set => Attributes = value ? Attributes | 0x80 : Attributes & ~0x80;
        }

        public SpritePiece Clone() => (SpritePiece)MemberwiseClone();
    }

    /// <summary>The area a picture covers around the origin of its pieces.</summary>
    public struct SpriteBounds
    {
        public SpriteBounds(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public int Left { get; }
        public int Top { get; }
        public int Right { get; }
        public int Bottom { get; }
        public int Width => Right - Left;
        public int Height => Bottom - Top;

        public static SpriteBounds Of(IEnumerable<SpritePiece> pieces, int size)
        {
            var list = pieces.ToList();
            return list.Count == 0 ? new SpriteBounds(0, 0, size, size)
                : new SpriteBounds(list.Min(p => p.X), list.Min(p => p.Y), list.Max(p => p.X) + size, list.Max(p => p.Y) + size);
        }

        public SpriteBounds Union(SpriteBounds other) =>
            new SpriteBounds(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
    }

    /// <summary>A set of tiles which stores equal and mirrored ones once.</summary>
    public sealed class TileSet
    {
        private readonly TileEncoding _encoding;
        private readonly List<byte> _data = new List<byte>();
        private readonly Dictionary<string, KeyValuePair<int, int>> _known = new Dictionary<string, KeyValuePair<int, int>>();

        public TileSet(TileEncoding encoding = TileEncoding.Planar4Bpp) => _encoding = encoding;

        public byte[] Data => _data.ToArray();
        public int Count => _data.Count / TileCodec.BytesPerTile(_encoding);

        /// <summary>Returns the number of the tile, and the flip bits which are needed to show it.</summary>
        internal KeyValuePair<int, int> Add(byte[] pixels)
        {
            if (_known.TryGetValue(Key(pixels, false, false), out var match)) return match;
            var bytes = new byte[TileCodec.BytesPerTile(_encoding)];
            for (int i = 0; i < 64; i++) SpriteAssembly.SetPixel(bytes, 0, i % 8, i / 8, pixels[i], _encoding);
            match = new KeyValuePair<int, int>(Count, 0);
            _data.AddRange(bytes);
            foreach (int flip in new[] { 0, 0x40, 0x80, 0xC0 })
            {
                string key = Key(pixels, (flip & 0x40) != 0, (flip & 0x80) != 0);
                if (!_known.ContainsKey(key)) _known.Add(key, new KeyValuePair<int, int>(match.Key, flip));
            }
            return match;
        }

        private static string Key(byte[] tile, bool flipX, bool flipY)
        {
            var key = new char[64];
            for (int i = 0; i < 64; i++) key[i] = (char)('A' + tile[(flipY ? 7 - i / 8 : i / 8) * 8 + (flipX ? 7 - i % 8 : i % 8)]);
            return new string(key);
        }
    }

    /// <summary>
    /// Puts pictures together from tiles, and takes them apart again. Tiles are 4bpp, or 2bpp like in backgrounds:
    /// there the attributes are the high byte of a tile map entry, and the palette in them selects 4 of 32 colours.
    /// </summary>
    public static class SpriteAssembly
    {
        public const int Tile = 8;
        public const int BytesPerTile = 32;

        public static byte GetPixel(byte[] tiles, int tile, int x, int y, TileEncoding encoding = TileEncoding.Planar4Bpp)
        {
            int size = TileCodec.BytesPerTile(encoding), row = tile * size + y * 2, shift = 7 - x;
            if (tile < 0 || (tile + 1) * size > tiles.Length) return 0;
            int value = tiles[row] >> shift & 1 | (tiles[row + 1] >> shift & 1) << 1;
            if (encoding == TileEncoding.Planar4Bpp) value |= (tiles[row + 16] >> shift & 1) << 2 | (tiles[row + 17] >> shift & 1) << 3;
            return (byte)value;
        }

        public static void SetPixel(byte[] tiles, int tile, int x, int y, int value, TileEncoding encoding = TileEncoding.Planar4Bpp)
        {
            int row = tile * TileCodec.BytesPerTile(encoding) + y * 2, mask = 0x80 >> x;
            void Plane(int at, int bit) => tiles[at] = (value >> bit & 1) != 0 ? (byte)(tiles[at] | mask) : (byte)(tiles[at] & ~mask);
            Plane(row, 0);
            Plane(row + 1, 1);
            if (encoding != TileEncoding.Planar4Bpp) return;
            Plane(row + 16, 2);
            Plane(row + 17, 3);
        }

        /// <summary>The first of the colours which a piece can show.</summary>
        public static int FirstColor(SpritePiece piece, TileEncoding encoding) => encoding == TileEncoding.Planar2Bpp ? (piece.Attributes >> 2 & 7) * 4 : 0;

        /// <summary>Calls back for every pixel of a piece with: tile, x and y in the tile, x and y in the picture.</summary>
        private static void Walk(SpritePiece piece, bool large, Action<int, int, int, int, int> pixel)
        {
            int size = large ? 16 : 8;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int sourceX = piece.FlipX ? size - 1 - x : x, sourceY = piece.FlipY ? size - 1 - y : y;
                    // The tiles of a large sprite are next to and below each other in a sheet with 16 tiles per row.
                    pixel(piece.Tile + sourceX / 8 + sourceY / 8 * 16, sourceX % 8, sourceY % 8, piece.X + x, piece.Y + y);
                }
        }

        /// <summary>Draws the pieces in order, later ones on top.</summary>
        public static IndexedImage Render(IReadOnlyList<SpritePiece> pieces, byte[] tiles, SpriteBounds bounds, bool large = false, TileEncoding encoding = TileEncoding.Planar4Bpp)
        {
            var image = new IndexedImage(bounds.Width, bounds.Height);
            foreach (var piece in pieces)
                Walk(piece, large, (tile, tileX, tileY, x, y) =>
                {
                    x -= bounds.Left;
                    y -= bounds.Top;
                    if (x < 0 || y < 0 || x >= image.Width || y >= image.Height) return;
                    byte value = GetPixel(tiles, tile, tileX, tileY, encoding);
                    if (value != 0) image.Pixels[y * image.Width + x] = (byte)(FirstColor(piece, encoding) + value);
                });
            return image;
        }

        /// <summary>
        /// Changes the tiles so that the same pieces show another picture.
        /// Returns null when that is not possible, because something was drawn where no piece is or a tile is needed twice.
        /// </summary>
        public static byte[] Retile(IReadOnlyList<SpritePiece> pieces, byte[] tiles, IndexedImage picture, SpriteBounds bounds, bool large = false, TileEncoding encoding = TileEncoding.Planar4Bpp)
        {
            var result = (byte[])tiles.Clone();
            var decided = new HashSet<int>();
            // From the top down: what a piece covers is up to the piece which is seen.
            var seen = new bool[picture.Pixels.Length];
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                int first = FirstColor(pieces[i], encoding);
                Walk(pieces[i], large, (tile, tileX, tileY, x, y) =>
                {
                    x -= bounds.Left;
                    y -= bounds.Top;
                    if (x < 0 || y < 0 || x >= picture.Width || y >= picture.Height || tile < 0 || (tile + 1) * TileCodec.BytesPerTile(encoding) > result.Length) return;
                    int at = y * picture.Width + x;
                    if (seen[at]) return;
                    // A colour of another palette cannot be shown here, which the check at the end notices.
                    int value = picture.Pixels[at] == 0 ? 0 : (picture.Pixels[at] - first) & TileCodec.Colors(encoding) - 1;
                    // Used again, which is fine as long as it is the same picture. The check at the end decides.
                    if (decided.Add(tile << 6 | tileY << 3 | tileX)) SetPixel(result, tile, tileX, tileY, value, encoding);
                    if (GetPixel(result, tile, tileX, tileY, encoding) != 0) seen[at] = true;
                });
            }
            return Render(pieces, result, bounds, large, encoding).Pixels.SequenceEqual(picture.Pixels) ? result : null;
        }

        /// <summary>Cuts a picture into 8 x 8 pieces. Equal and mirrored tiles are stored once.</summary>
        public static List<SpritePiece> Build(IndexedImage picture, SpriteBounds bounds, int attributes, out byte[] tiles)
        {
            var set = new TileSet();
            var pieces = Build(picture, bounds, attributes, set);
            tiles = set.Data;
            return pieces;
        }

        /// <summary>The same with tiles which are shared by several pictures.</summary>
        public static List<SpritePiece> Build(IndexedImage picture, SpriteBounds bounds, int attributes, TileSet tiles)
        {
            var pieces = new List<SpritePiece>();
            for (int top = 0; top < picture.Height;)
            {
                if (!RowHasPixels(picture, top, 0, picture.Width, 1))
                {
                    top++;
                    continue;
                }
                for (int left = 0; left < picture.Width;)
                {
                    // Start where something is drawn, so that fewer pieces are needed.
                    if (!RowHasPixels(picture, top, left, 1, Tile))
                    {
                        left++;
                        continue;
                    }
                    var match = tiles.Add(Cut(picture, left, top));
                    pieces.Add(new SpritePiece { X = left + bounds.Left, Y = top + bounds.Top, Tile = match.Key, Attributes = attributes & 0x3E | match.Value });
                    left += Tile;
                }
                top += Tile;
            }
            return pieces;
        }

        /// <summary>
        /// Cuts a 2bpp background into the tiles of its grid. Every square of 8 x 8 pixels has to use colours of one palette only.
        /// </summary>
        /// <param name="gridX">A position in the picture where a column of the grid starts.</param>
        public static List<SpritePiece> BuildBackground(IndexedImage picture, SpriteBounds bounds, int gridX, int gridY, int attributes, TileSet tiles)
        {
            var pieces = new List<SpritePiece>();
            for (int top = gridY % Tile - Tile; top < picture.Height; top += Tile)
                for (int left = gridX % Tile - Tile; left < picture.Width; left += Tile)
                {
                    var pixels = Cut(picture, left, top);
                    var used = pixels.Where(p => p != 0).ToList();
                    if (used.Count == 0) continue;
                    int palette = used[0] / 4;
                    var match = tiles.Add(pixels.Select(p => (byte)(p == 0 ? 0 : p % 4)).ToArray());
                    pieces.Add(new SpritePiece { X = left + bounds.Left, Y = top + bounds.Top, Tile = match.Key, Attributes = attributes & 0x20 | palette << 2 | match.Value });
                }
            return pieces;
        }

        private static bool RowHasPixels(IndexedImage picture, int top, int left, int width, int height)
        {
            for (int y = top; y < Math.Min(top + height, picture.Height); y++)
                for (int x = left; x < left + width; x++)
                    if (picture.Pixels[y * picture.Width + x] != 0) return true;
            return false;
        }

        private static byte[] Cut(IndexedImage picture, int left, int top)
        {
            var tile = new byte[64];
            for (int y = Math.Max(0, -top); y < 8 && top + y < picture.Height; y++)
                for (int x = Math.Max(0, -left); x < 8 && left + x < picture.Width; x++)
                    tile[y * 8 + x] = picture.Pixels[(top + y) * picture.Width + left + x];
            return tile;
        }
    }
}
