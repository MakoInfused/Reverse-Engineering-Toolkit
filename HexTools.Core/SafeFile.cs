using System.IO;

namespace HexTools.Core
{
    /// <summary>Writes files in a way that a full disk cannot leave half a file behind.</summary>
    public static class SafeFile
    {
        public static void Write(string path, byte[] data)
        {
            string temporary = path + ".saving";
            File.WriteAllBytes(temporary, data);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
    }

    /// <summary>The checksum which programs for ROMs show.</summary>
    public static class Crc32
    {
        private static readonly uint[] Table = CreateTable();

        private static uint[] CreateTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? value >> 1 ^ 0xEDB88320 : value >> 1;
                table[i] = value;
            }
            return table;
        }

        public static uint Compute(byte[] data)
        {
            uint value = 0xFFFFFFFF;
            foreach (byte b in data) value = value >> 8 ^ Table[(byte)(value ^ b)];
            return ~value;
        }
    }
}
