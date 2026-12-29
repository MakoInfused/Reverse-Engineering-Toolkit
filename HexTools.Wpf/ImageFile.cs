using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>Converts between indexed images, WPF bitmaps and files.</summary>
    public static class ImageFile
    {
        public const string SaveFilter = "PNG image|*.png|Bitmap|*.bmp|TIFF image|*.tiff|GIF image|*.gif";
        public const string OpenFilter = "Images|*.png;*.bmp;*.tif;*.tiff;*.gif";

        public static BitmapSource ToBitmap(IndexedImage image, IReadOnlyList<Rgb> palette)
        {
            var colors = palette.Select(HexColorSwatch.ToColor).ToList();
            while (colors.Count < 256) colors.Add(Colors.Black);
            var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Indexed8, new BitmapPalette(colors), image.Pixels, image.Width);
            bitmap.Freeze();
            return bitmap;
        }

        public static BitmapSource ToBitmap(ColorImage image)
        {
            var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, image.Pixels, image.Width * 4);
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>Reads an image with its colours. Pixels which are mostly transparent have no alpha.</summary>
        public static ColorImage ReadColorImage(string path)
        {
            var converted = new FormatConvertedBitmap(Open(path), PixelFormats.Bgra32, null, 0);
            var image = new ColorImage(converted.PixelWidth, converted.PixelHeight);
            converted.CopyPixels(image.Pixels, image.Width * 4, 0);
            return image;
        }

        public static void Save(BitmapSource bitmap, string path)
        {
            BitmapEncoder encoder;
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".bmp": encoder = new BmpBitmapEncoder(); break;
                case ".tif":
                case ".tiff": encoder = new TiffBitmapEncoder(); break;
                case ".gif": encoder = new GifBitmapEncoder(); break;
                default: encoder = new PngBitmapEncoder(); break;
            }
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }

        private static BitmapSource Open(string path)
        {
            using (var stream = File.OpenRead(path))
                return BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        }

        private static Rgb[] ReadColors(BitmapSource bitmap, out bool[] transparent)
        {
            var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            int stride = bitmap.PixelWidth * 4;
            var data = new byte[stride * bitmap.PixelHeight];
            converted.CopyPixels(data, stride, 0);
            var colors = new Rgb[bitmap.PixelWidth * bitmap.PixelHeight];
            transparent = new bool[colors.Length];
            for (int i = 0; i < colors.Length; i++)
            {
                colors[i] = new Rgb(data[i * 4 + 2], data[i * 4 + 1], data[i * 4]);
                transparent[i] = data[i * 4 + 3] < 128;
            }
            return colors;
        }

        public static IReadOnlyList<Rgb> ReadFirstRow(string path)
        {
            var bitmap = Open(path);
            return ReadColors(bitmap, out _).Take(bitmap.PixelWidth).ToList();
        }

        /// <summary>Reads the indexes and the palette of an image as they are in the file. Returns null when it has no palette.</summary>
        public static IndexedImage ReadPaletteImage(string path, out IReadOnlyList<Rgb> palette)
        {
            var image = ReadStored(Open(path), out var colors);
            palette = colors;
            return image;
        }

        private static IndexedImage ReadStored(BitmapSource bitmap, out IReadOnlyList<Rgb> palette)
        {
            palette = null;
            int width = bitmap.PixelWidth, height = bitmap.PixelHeight, bits = bitmap.Format.BitsPerPixel;
            if (bitmap.Palette == null || bits > 8) return null;
            palette = bitmap.Palette.Colors.Select(c => new Rgb(c.R, c.G, c.B)).ToList();
            var pixels = new byte[width * height];
            int stride = (width * bits + 7) / 8;
            var data = new byte[stride * height];
            bitmap.CopyPixels(data, stride, 0);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = (byte)(data[y * stride + x * bits / 8] >> (8 - bits - x * bits % 8) & (1 << bits) - 1);
            return new IndexedImage(width, height, pixels);
        }

        /// <summary>
        /// Reads an image as palette indexes. Images with a palette keep their indexes,
        /// other images may only use colors of <paramref name="palette"/>.
        /// </summary>
        public static IndexedImage ReadIndexed(string path, IReadOnlyList<Rgb> palette)
        {
            var bitmap = Open(path);
            int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
            var pixels = new byte[width * height];

            var indexed = ReadStored(bitmap, out var storedColors);
            if (indexed != null)
            {
                pixels = indexed.Pixels;
                // Some image tools sort the palette when they save.
                var stored = storedColors.Select(c => c.ToSnes()).ToList();
                var moved = new Dictionary<byte, byte>();
                foreach (byte index in pixels.Distinct())
                {
                    if (index < palette.Count && index < stored.Count && palette[index].ToSnes() == stored[index]) continue;
                    int found = index < stored.Count ? palette.ToList().FindIndex(c => c.ToSnes() == stored[index]) : -1;
                    // Made with another palette on purpose, such as shades of grey.
                    if (found < 0) return new IndexedImage(width, height, pixels);
                    moved[index] = (byte)found;
                }
                return new IndexedImage(width, height, pixels.Select(p => moved.TryGetValue(p, out byte to) ? to : p).ToArray());
            }

            // Compare the way the console stores colors, because image tools round differently.
            var indexes = new Dictionary<ushort, byte>();
            for (int i = palette.Count - 1; i >= 0; i--) indexes[palette[i].ToSnes()] = (byte)i;
            var colors = ReadColors(bitmap, out var transparent);
            for (int i = 0; i < colors.Length; i++)
            {
                if (transparent[i]) continue;
                if (!indexes.TryGetValue(colors[i].ToSnes(), out pixels[i]))
                    throw new FormatException($"The color {colors[i]} at {i % width}, {i / width} is not in the preview palette.");
            }
            return new IndexedImage(width, height, pixels);
        }
    }
}
