using Newtonsoft.Json;

namespace HexTools.Core
{
    /// <summary>
    /// How a console shows the ROM to its program: in banks of one size, which always appear at the same address.
    /// The defaults are for SNES LoROM. HiROM has banks of 0x10000 bytes at 0x0000, and many NES games have 0x4000 bytes at 0x8000.
    /// All offsets are without the header of the file.
    /// </summary>
    public sealed class BankLayout
    {
        /// <summary>Bytes per bank.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Size { get; set; } = 0x8000;

        /// <summary>The address of the first byte of a bank.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Window { get; set; } = 0x8000;

        /// <summary>The number of the bank at the start of the ROM.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int First { get; set; }

        /// <summary>The part of a bank number which counts. The rest are copies of the same banks.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Mask { get; set; } = 0x7F;

        public int WindowEnd => Window + Size;

        /// <summary>Where a bank starts in the ROM.</summary>
        public int ToOffset(int bank) => (bank & Mask) * Size - (First & Mask) * Size;
        public int ToOffset(int bank, int address) => ToOffset(bank) + address - Window;

        /// <summary>The number of the bank which has this byte.</summary>
        public int ToBank(int offset) => First + offset / Size;
    }
}
