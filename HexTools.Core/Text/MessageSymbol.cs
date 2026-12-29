using System;

namespace HexTools.Core
{
    /// <summary>Something which can be put into a message but is hard to type, such as a line break.</summary>
    public sealed class MessageSymbol
    {
        /// <summary>Shown on the button and used for searching.</summary>
        public string Name { get; set; }

        /// <summary>Heading for symbols which belong together.</summary>
        public string Group { get; set; }

        /// <summary>What is put into the text.</summary>
        public string Text { get; set; }

        /// <summary>The bytes it needs.</summary>
        public int Length { get; set; } = 1;

        /// <summary>A remark, or null.</summary>
        public string Description { get; set; }

        /// <summary>Draws it. May be null, or return null.</summary>
        public Func<ColorImage> Picture { get; set; }
    }
}
