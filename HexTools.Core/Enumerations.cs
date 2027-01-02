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
        /// <summary>An address of the console, converted to a place in the file without its header. See <see cref="BankLayout"/>.</summary>
        PC,
        /// <summary>A place in the file without its header, converted to an address of the console.</summary>
        Console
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

    /// <summary>How the pixels of tiles are stored. A plane has one bit of every pixel.</summary>
    public enum TileEncoding
    {
        /// <summary>One byte for every pixel, as in Mode 7 of the SNES.</summary>
        None,
        /// <summary>4 colors, rows of two planes. The Game Boy has the same.</summary>
        Planar2Bpp,
        /// <summary>16 colors, twice the one with 4 colors.</summary>
        Planar4Bpp,
        /// <summary>2 colors, one byte for every row.</summary>
        Planar1Bpp,
        /// <summary>4 colors, one plane behind the other.</summary>
        Planar2BppNes,
        /// <summary>8 colors, two planes as with 4 colors and then the third one.</summary>
        Planar3Bpp,
        /// <summary>256 colors, four times the one with 4 colors.</summary>
        Planar8Bpp
    }

    /// <summary>What happens when imported data is larger than the original.</summary>
    public enum DataManagement { Manual, Automatic }
}
