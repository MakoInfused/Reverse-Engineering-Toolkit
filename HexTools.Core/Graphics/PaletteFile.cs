using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HexTools.Core
{
    /// <summary>Palettes in the formats of common graphics tools.</summary>
    public static class PaletteFile
    {
        private const int PalLength = 0x300;

        /// <summary>256 colours with three bytes each.</summary>
        public static byte[] ToPal(IReadOnlyList<Rgb> colors)
        {
            var data = new byte[PalLength];
            for (int i = 0; i < colors.Count; i++)
            {
                data[i * 3] = colors[i].R;
                data[i * 3 + 1] = colors[i].G;
                data[i * 3 + 2] = colors[i].B;
            }
            return data;
        }

        public static Rgb[] FromPal(byte[] data)
        {
            if (data.Length != PalLength) throw new FormatException($"A .pal file has to be {PalLength} bytes long.");
            return Enumerable.Range(0, 256).Select(i => new Rgb(data[i * 3], data[i * 3 + 1], data[i * 3 + 2])).ToArray();
        }

        public static string ToGimp(IReadOnlyList<Rgb> colors) =>
            "GIMP Palette\r\n" + string.Concat(colors.Select(c => $"{c.R,3} {c.G,3} {c.B,3} {c}\r\n"));

        public static Rgb[] FromGimp(string text)
        {
            var lines = text.Split('\n').Select(l => l.Trim()).ToList();
            if (lines[0] != "GIMP Palette") throw new FormatException("A .gpl file has to start with \"GIMP Palette\".");
            var colors = new List<Rgb>();
            foreach (string line in lines.Skip(1).Where(l => l.Length > 0 && char.IsDigit(l[0])))
            {
                var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3) throw new FormatException($"This line is not a colour: {line}");
                colors.Add(new Rgb(Channel(parts[0]), Channel(parts[1]), Channel(parts[2])));
            }
            return colors.ToArray();
        }

        private static byte Channel(string text) => byte.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);

        public static Encoding GimpEncoding => Encoding.ASCII;
    }
}
