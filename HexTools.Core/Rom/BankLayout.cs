using Newtonsoft.Json;

namespace HexTools.Core
{
    /// <summary>
    /// How a console shows the ROM to its program: in banks of one size, which always appear at the same address.
    /// It depends on the cartridge, so the editor finds out and tells the <see cref="RomDocument"/>. SNES LoROM has banks of 0x8000 bytes at 0x8000, HiROM has banks of 0x10000 bytes at 0x0000, and many NES games have 0x4000 bytes at 0x8000.
    /// All offsets are without the header of the file.
    /// </summary>
    public sealed class BankLayout
    {
        /// <summary>Bytes per bank.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Size { get; set; }

        /// <summary>The address of the first byte of a bank.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Window { get; set; }

        /// <summary>The number of the bank at the start of the ROM.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int First { get; set; }

        /// <summary>The part of a bank number which counts. The rest are copies of the same banks.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Mask { get; set; } = 0xFF;

        /// <summary>Where the program cannot reach the ROM anymore, because its banks are used for something else. 0 when it reaches all of it.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Limit { get; set; }

        public int WindowEnd => Window + Size;

        /// <summary>Where a bank starts in the ROM.</summary>
        public int ToOffset(int bank) => (bank & Mask) * Size - (First & Mask) * Size;
        public int ToOffset(int bank, int address) => ToOffset(bank) + address - Window;

        /// <summary>The number of the bank which has this byte.</summary>
        public int ToBank(int offset) => First + offset / Size;

        /// <summary>The first byte which is not in the bank of this one anymore.</summary>
        public int FindBankEnd(int offset) => (offset / Size + 1) * Size;

        /// <summary>The address with its bank, as the program has it.</summary>
        public int ToAddress(int offset) => ToBank(offset) << 16 | Window + offset % Size;

        /// <summary>The place of an address with its bank. 0 when it is not in the ROM, for example in the RAM.</summary>
        public int FromAddress(int address)
        {
            int inBank = address & 0xFFFF;
            return inBank < Window || inBank >= WindowEnd ? 0 : ToOffset(address >> 16, inBank);
        }
    }
}
