namespace HexTools.Core
{
    /// <summary>What a SNES ROM says about itself.</summary>
    public static class SnesCartridge
    {
        // The information is at $FFC0 for the program, so its place in the file depends on the layout.
        private const int LoRomInformation = 0x7FC0, HiRomInformation = 0xFFC0, Mode = 0x15, Complement = 0x1C, Checksum = 0x1E, InformationLength = 0x20;

        /// <summary>32 KB in the upper half of every bank.</summary>
        public static BankLayout LoRom => new BankLayout { Size = 0x8000, Window = 0x8000, Mask = 0x7F, Limit = 0x3F0000 };

        /// <summary>64 KB in every bank, starting with $C0.</summary>
        public static BankLayout HiRom => new BankLayout { Size = 0x10000, First = 0xC0, Mask = 0x3F };

        /// <summary>Finds the layout in the information of the cartridge. Null when there is none, or when it is another kind.</summary>
        public static BankLayout FindLayout(byte[] data, int headerSize)
        {
            // Fast ROMs have the bit 0x10 too.
            if (HasInformation(data, headerSize + LoRomInformation, 0x20)) return LoRom;
            if (HasInformation(data, headerSize + HiRomInformation, 0x21)) return HiRom;
            return null;
        }

        private static bool HasInformation(byte[] data, int at, int mode) =>
            at + InformationLength <= data.Length && (data[at + Mode] & 0xEF) == mode && (ReadWord(data, at + Complement) ^ ReadWord(data, at + Checksum)) == 0xFFFF;

        private static int ReadWord(byte[] data, int at) => data[at] | data[at + 1] << 8;
    }
}
