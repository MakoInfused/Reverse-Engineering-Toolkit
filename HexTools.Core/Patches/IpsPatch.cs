using System;
using System.IO;
using System.Text;

namespace HexTools.Core
{
    /// <summary>
    /// The IPS format: "PATCH", then records with an address of 3 bytes and a length of 2, then "EOF". A record of the length 0 repeats one byte.
    /// Behind "EOF" can be the length of a result which is shorter than the original.
    /// </summary>
    public sealed class IpsPatch : IPatchFormat
    {
        private const int EndMark = 0x454F46, LargestAddress = 0xFFFFFF, LongestRecord = 0xFFFF;

        /// <summary>A new record costs 5 bytes, so it is cheaper to repeat a few which are the same.</summary>
        private const int SmallestGap = 6;

        /// <summary>A repeated byte costs 8, and the record behind it 5 more.</summary>
        private const int ShortestRun = 14;

        private static readonly byte[] Start = Encoding.ASCII.GetBytes("PATCH"), End = Encoding.ASCII.GetBytes("EOF");

        public string Name => "IPS";
        public string Extension => ".ips";

        public byte[] Create(byte[] original, byte[] changed)
        {
            if (changed.Length > LargestAddress + 1) throw new InvalidOperationException("IPS patches only reach up to 16 MB.");
            var output = new MemoryStream();
            output.Write(Start, 0, Start.Length);
            // What is behind the end of the original always counts as changed, because not every program fills it with zeros.
            bool IsChanged(int at) => at >= original.Length || original[at] != changed[at];
            int position = 0;
            while (position < changed.Length)
            {
                if (!IsChanged(position))
                {
                    position++;
                    continue;
                }
                int end = position + 1;
                for (int i = end; i < changed.Length && i < end + SmallestGap; i++)
                    if (IsChanged(i)) end = i + 1;
                WritePart(output, changed, position, end);
                position = end;
            }
            output.Write(End, 0, End.Length);
            if (changed.Length < original.Length) WriteNumber(output, changed.Length, 3);
            return output.ToArray();
        }

        private static void WritePart(Stream output, byte[] data, int start, int end)
        {
            int literal = start;
            for (int i = start; i < end;)
            {
                int run = i + 1;
                while (run < end && data[run] == data[i]) run++;
                if (run - i >= ShortestRun)
                {
                    WriteBytes(output, data, literal, i);
                    WriteRun(output, data, i, run);
                    literal = run;
                }
                i = run;
            }
            WriteBytes(output, data, literal, end);
        }

        private static void WriteBytes(Stream output, byte[] data, int start, int end)
        {
            while (start < end)
            {
                // This address would look like the end of the patch.
                if (start == EndMark) start--;
                int length = Math.Min(end - start, LongestRecord);
                WriteNumber(output, start, 3);
                WriteNumber(output, length, 2);
                output.Write(data, start, length);
                start += length;
            }
        }

        private static void WriteRun(Stream output, byte[] data, int start, int end)
        {
            while (start < end)
            {
                if (start == EndMark)
                {
                    WriteBytes(output, data, start, start + 1);
                    start++;
                    continue;
                }
                int length = Math.Min(end - start, LongestRecord);
                WriteNumber(output, start, 3);
                WriteNumber(output, 0, 2);
                WriteNumber(output, length, 2);
                output.WriteByte(data[start]);
                start += length;
            }
        }

        private static void WriteNumber(Stream output, int value, int length)
        {
            for (int i = length - 1; i >= 0; i--) output.WriteByte((byte)(value >> i * 8));
        }

        public byte[] Apply(byte[] original, byte[] patch)
        {
            for (int i = 0; i < Start.Length; i++)
                if (i >= patch.Length || patch[i] != Start[i]) throw new InvalidDataException("The file is not an IPS patch.");
            var result = (byte[])original.Clone();
            int position = Start.Length, size = original.Length;
            int Read(int length)
            {
                if (position + length > patch.Length) throw new InvalidDataException("The IPS patch is damaged: its end is missing.");
                int value = 0;
                for (; length > 0; length--) value = value << 8 | patch[position++];
                return value;
            }
            while (true)
            {
                int address = Read(3);
                if (address == EndMark) break;
                int length = Read(2), run = -1;
                if (length == 0)
                {
                    length = Read(2);
                    run = Read(1);
                }
                else if (position + length > patch.Length) throw new InvalidDataException("The IPS patch is damaged: its end is missing.");

                if (address + length > result.Length) Array.Resize(ref result, Math.Max(address + length, Math.Min(result.Length * 2, LargestAddress + LongestRecord)));
                size = Math.Max(size, address + length);
                if (run < 0)
                {
                    Buffer.BlockCopy(patch, position, result, address, length);
                    position += length;
                }
                else
                    for (int i = 0; i < length; i++) result[address + i] = (byte)run;
            }
            if (position + 3 == patch.Length) size = Math.Min(size, Read(3));
            Array.Resize(ref result, size);
            return result;
        }
    }
}
