using System;
using System.Collections.Generic;

namespace HexTools.Core
{
    /// <summary>An image with one palette index per byte.</summary>
    public sealed class IndexedImage
    {
        public IndexedImage(int width, int height, byte[] pixels = null)
        {
            Width = width;
            Height = height;
            Pixels = pixels ?? new byte[width * height];
            if (Pixels.Length != width * height) throw new ArgumentException("The pixels do not match the size.");
        }

        public int Width { get; }
        public int Height { get; }
        public byte[] Pixels { get; }

        public void CopyTo(IndexedImage target, int sourceX, int sourceY, int width, int height, int targetX, int targetY)
        {
            for (int y = 0; y < height; y++)
                Buffer.BlockCopy(Pixels, (sourceY + y) * Width + sourceX, target.Pixels, (targetY + y) * target.Width + targetX, width);
        }

        public IndexedImage Clone() => new IndexedImage(Width, Height, (byte[])Pixels.Clone());
    }

    /// <summary>8x8 tiles of the SNES and the NES, laid out 16 tiles wide.</summary>
    public static class TileCodec
    {
        public const int SheetWidth = 128;
        private const int TilesPerRow = SheetWidth / 8;

        /// <summary>All encodings with their names, the ones with few colors first.</summary>
        public static IReadOnlyList<KeyValuePair<TileEncoding, string>> Names { get; } = new[]
        {
            Name(TileEncoding.Planar1Bpp, "1 bit per pixel"), Name(TileEncoding.Planar2Bpp, "2 bits per pixel"), Name(TileEncoding.Planar2BppNes, "2 bits per pixel, NES"),
            Name(TileEncoding.Planar3Bpp, "3 bits per pixel"), Name(TileEncoding.Planar4Bpp, "4 bits per pixel"), Name(TileEncoding.Planar8Bpp, "8 bits per pixel"),
            Name(TileEncoding.None, "1 byte per pixel (Mode 7)")
        };

        private static KeyValuePair<TileEncoding, string> Name(TileEncoding encoding, string name) => new KeyValuePair<TileEncoding, string>(encoding, name);

        private static int Planes(TileEncoding encoding)
        {
            switch (encoding)
            {
                case TileEncoding.Planar1Bpp: return 1;
                case TileEncoding.Planar2Bpp:
                case TileEncoding.Planar2BppNes: return 2;
                case TileEncoding.Planar3Bpp: return 3;
                case TileEncoding.Planar4Bpp: return 4;
                default: return 8;
            }
        }

        public static int BytesPerTile(TileEncoding encoding) => Planes(encoding) * 8;

        public static int Colors(TileEncoding encoding) => 1 << Planes(encoding);

        /// <summary>The byte of a tile which has this row of a plane.</summary>
        private static int PlaneByte(TileEncoding encoding, int plane, int y) =>
            encoding == TileEncoding.Planar1Bpp || encoding == TileEncoding.Planar2BppNes ? plane * 8 + y
            : encoding == TileEncoding.Planar3Bpp && plane == 2 ? 16 + y
            : plane / 2 * 16 + y * 2 + plane % 2;

        /// <summary>The first byte of the data which has something of a pixel of the sheet.</summary>
        public static int FindByte(int x, int y, TileEncoding encoding) =>
            FindTile(x, y, encoding) + (encoding == TileEncoding.None ? y % 8 * 8 + x % 8 : PlaneByte(encoding, 0, y % 8));

        /// <summary>The start of the tile at this pixel of the sheet.</summary>
        public static int FindTile(int x, int y, TileEncoding encoding) => (y / 8 * TilesPerRow + x / 8) * BytesPerTile(encoding);

        public static IndexedImage Decode(byte[] data, int height, TileEncoding encoding)
        {
            var image = new IndexedImage(SheetWidth, height);
            int size = BytesPerTile(encoding);
            for (int tile = 0; tile < TilesPerRow * ((height + 7) / 8) && (tile + 1) * size <= data.Length; tile++)
                for (int y = 0; y < 8; y++)
                {
                    int row = tile / TilesPerRow * 8 + y;
                    if (row >= height) break;
                    for (int x = 0; x < 8; x++)
                        image.Pixels[row * SheetWidth + tile % TilesPerRow * 8 + x] = GetPixel(data, tile * size, x, y, encoding);
                }
            return image;
        }

        private static byte GetPixel(byte[] data, int tile, int x, int y, TileEncoding encoding)
        {
            if (encoding == TileEncoding.None) return data[tile + y * 8 + x];
            int shift = 7 - x, pixel = 0;
            for (int plane = Planes(encoding) - 1; plane >= 0; plane--) pixel = pixel << 1 | data[tile + PlaneByte(encoding, plane, y)] >> shift & 1;
            return (byte)pixel;
        }

        /// <summary>Encodes the first <paramref name="length"/> bytes worth of tiles.</summary>
        public static byte[] Encode(IndexedImage image, int length, TileEncoding encoding)
        {
            var data = new byte[length];
            int size = BytesPerTile(encoding);
            for (int tile = 0; (tile + 1) * size <= length; tile++)
                for (int y = 0; y < 8; y++)
                {
                    int row = tile / TilesPerRow * 8 + y;
                    if (row >= image.Height) break;
                    for (int x = 0; x < 8; x++)
                    {
                        int pixel = image.Pixels[row * SheetWidth + tile % TilesPerRow * 8 + x];
                        if (encoding == TileEncoding.None)
                        {
                            data[tile * size + y * 8 + x] = (byte)pixel;
                            continue;
                        }
                        for (int plane = 0; plane < Planes(encoding); plane++)
                            data[tile * size + PlaneByte(encoding, plane, y)] |= (byte)((pixel >> plane & 1) << 7 - x);
                    }
                }
            return data;
        }
    }
}
