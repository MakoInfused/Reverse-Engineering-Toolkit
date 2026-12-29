namespace HexTools.Core
{
    public enum Endian { Little, Big }

    /// <summary>How an offset is stored or presented.</summary>
    public enum AddressFormat
    {
        /// <summary>Used as it is.</summary>
        Raw,
        /// <summary>The position in the list is used instead of the offset.</summary>
        Index,
        /// <summary>A LoROM address, converted to a PC offset.</summary>
        PC,
        /// <summary>A PC offset, converted to a LoROM address.</summary>
        SnesLoRom
    }

    /// <summary>How a table finds its number of rows.</summary>
    public enum CountMode
    {
        /// <summary>A fixed number.</summary>
        Value,
        /// <summary>Read from the ROM, at the start of the table.</summary>
        Pointer,
        /// <summary>Read from the ROM, one entry for every item in the list.</summary>
        Indexed,
        /// <summary>Rows run until a 0xFF byte.</summary>
        Terminated
    }

    public enum TileEncoding { None, Planar2Bpp, Planar4Bpp }

    /// <summary>What happens when imported data is larger than the original.</summary>
    public enum DataManagement { Manual, Automatic }
}
