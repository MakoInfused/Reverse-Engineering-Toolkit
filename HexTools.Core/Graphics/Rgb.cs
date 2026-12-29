using System;

namespace HexTools.Core
{
    /// <summary>A colour without a dependency on any drawing library.</summary>
    public struct Rgb : IEquatable<Rgb>
    {
        public Rgb(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }

        public byte R { get; }
        public byte G { get; }
        public byte B { get; }

        /// <summary>Expands 5 bits per channel to 8.</summary>
        public static Rgb FromSnes(ushort value) => new Rgb(Expand(value), Expand(value >> 5), Expand(value >> 10));

        private static byte Expand(int channel)
        {
            channel &= 31;
            return (byte)(channel << 3 | channel >> 2);
        }

        public ushort ToSnes() => (ushort)(B >> 3 << 10 | G >> 3 << 5 | R >> 3);

        public bool Equals(Rgb other) => R == other.R && G == other.G && B == other.B;
        public override bool Equals(object obj) => obj is Rgb other && Equals(other);
        public override int GetHashCode() => R << 16 | G << 8 | B;
        public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
    }
}
