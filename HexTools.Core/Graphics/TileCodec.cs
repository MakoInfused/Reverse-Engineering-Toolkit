using System;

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

    /// <summary>SNES planar 8x8 tiles, laid out 16 tiles wide.</summary>
    public static class TileCodec
    {
        public const int SheetWidth = 128;
        private const int TilesPerRow = SheetWidth / 8;

        public static int BytesPerTile(TileEncoding encoding) =>
            encoding == TileEncoding.Planar2Bpp ? 16 : encoding == TileEncoding.Planar4Bpp ? 32 : 64;

        public static int Colors(TileEncoding encoding) =>
            encoding == TileEncoding.Planar2Bpp ? 4 : encoding == TileEncoding.Planar4Bpp ? 16 : 256;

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
            int shift = 7 - x, row = tile + y * 2;
            int pixel = data[row] >> shift & 1 | (data[row + 1] >> shift & 1) << 1;
            if (encoding == TileEncoding.Planar4Bpp)
                pixel |= (data[row + 16] >> shift & 1) << 2 | (data[row + 17] >> shift & 1) << 3;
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
                        int shift = 7 - x, at = tile * size + y * 2;
                        data[at] |= (byte)((pixel & 1) << shift);
                        data[at + 1] |= (byte)((pixel >> 1 & 1) << shift);
                        if (encoding != TileEncoding.Planar4Bpp) continue;
                        data[at + 16] |= (byte)((pixel >> 2 & 1) << shift);
                        data[at + 17] |= (byte)((pixel >> 3 & 1) << shift);
                    }
                }
            return data;
        }
    }
}
