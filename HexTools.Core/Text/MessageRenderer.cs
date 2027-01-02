using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>What a game shows at once. Games add their own data to this.</summary>
    public class MessagePage
    {
        /// <summary>Remarks for the user, such as a line which is too long.</summary>
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>
    /// Draws text the way a game shows it. The codes, the graphics and the layout of the window belong to the game,
    /// so the editor of that game derives from this.
    /// </summary>
    public abstract class MessageRenderer
    {
        /// <summary>Splits encoded text into what is shown at once.</summary>
        public abstract IReadOnlyList<MessagePage> Parse(byte[] text);

        /// <summary>Draws a page returned by <see cref="Parse"/>. Throws <see cref="RomRangeException"/> when the graphics are missing.</summary>
        public abstract ColorImage Render(RomDocument rom, MessagePage page);

        /// <summary>
        /// What the user can insert, in the order it is shown. Without knowing the game these are
        /// all entries of the text table which are not a single key on a keyboard.
        /// </summary>
        public virtual IReadOnlyList<MessageSymbol> GetSymbols(RomDocument rom, TextTable table) => table.Entries.Keys
            .Where(code => !IsTyped(table, code))
            .Select(code => new MessageSymbol { Name = NameOf(table, code), Group = "Special characters", Text = TextOf(table, code), Length = TextTable.LengthOf(code) }).ToList();

        /// <summary>The text for a code. Reading it back always gives the same code.</summary>
        protected static string TextOf(TextTable table, int code)
        {
            int length = TextTable.LengthOf(code);
            var bytes = Enumerable.Range(1, length).Select(i => (byte)(code >> 8 * (length - i))).ToArray();
            string text = table.Decode(bytes);
            // Some texts can also be read as several shorter ones.
            return table.Encode(text).SequenceEqual(bytes) ? text : TextTable.Unknown(code);
        }

        /// <summary>The text without its brackets.</summary>
        protected static string NameOf(TextTable table, int code)
        {
            string text = table.Entries[code].Replace("\\n", "");
            return text.Length > 2 && text[0] == '<' && text[text.Length - 1] == '>' ? text.Substring(1, text.Length - 2) : text;
        }

        /// <summary>True for letters, digits and signs which are on every keyboard, and for codes without a text.</summary>
        protected static bool IsTyped(TextTable table, int code)
        {
            string text = table.Entries[code];
            return text.Length == 0 || text.Length == 1 && text[0] >= ' ' && text[0] <= '~';
        }
    }
}
