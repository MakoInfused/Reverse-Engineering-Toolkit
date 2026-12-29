using System;
using System.Collections.Generic;

namespace HexTools.Core
{
    /// <summary>An image with a colour per pixel, for pictures which mix palettes. Pixels are 0xAARRGGBB.</summary>
    public sealed class ColorImage
    {
        public ColorImage(int width, int height, Rgb? fill = null)
        {
            Width = width;
            Height = height;
            Pixels = new int[width * height];
            if (fill.HasValue) Fill(0, 0, width, height, fill.Value);
        }

        public int Width { get; }
        public int Height { get; }
        public int[] Pixels { get; }

        public static int Pack(Rgb color) => unchecked((int)0xFF000000) | color.R << 16 | color.G << 8 | color.B;
        public static Rgb Unpack(int pixel) => new Rgb((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel);

        public void Fill(int left, int top, int width, int height, Rgb color)
        {
            for (int y = Math.Max(0, top); y < Math.Min(Height, top + height); y++)
                for (int x = Math.Max(0, left); x < Math.Min(Width, left + width); x++)
                    Pixels[y * Width + x] = Pack(color);
        }

        /// <summary>A copy with left and right exchanged.</summary>
        public ColorImage Mirror()
        {
            var result = new ColorImage(Width, Height);
            for (int i = 0; i < Pixels.Length; i++) result.Pixels[i / Width * Width + Width - 1 - i % Width] = Pixels[i];
            return result;
        }

        /// <summary>Draws an image. Colour 0 is transparent, like it is on the console.</summary>
        public void Draw(IndexedImage image, IReadOnlyList<Rgb> palette, int left, int top, bool flipX = false, bool opaque = false)
        {
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                {
                    int targetX = left + (flipX ? image.Width - 1 - x : x), targetY = top + y;
                    int pixel = image.Pixels[y * image.Width + x];
                    if (pixel == 0 && !opaque || pixel >= palette.Count || targetX < 0 || targetY < 0 || targetX >= Width || targetY >= Height) continue;
                    Pixels[targetY * Width + targetX] = Pack(palette[pixel]);
                }
        }
    }
}
