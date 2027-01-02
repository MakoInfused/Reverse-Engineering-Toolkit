using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HexTools.Core
{
    /// <summary>
    /// The font table of the game: which bytes stand for which text. Stored as .tbl files with one "HEX=text" per line.
    /// </summary>
    public sealed class TextTable
    {
        // Some symbols end with a literal "\\n", a hint for other tools to start a new line. It is not part of the text.
        private const string NewLineHint = "\\n";
        private static readonly Encoding FileEncoding = Encoding.GetEncoding(1252);

        public static TextTable Current { get; } = new TextTable();

        private readonly SortedDictionary<int, string> _entries = new SortedDictionary<int, string>();
        private Dictionary<string, int> _codes = new Dictionary<string, int>(StringComparer.Ordinal);

        // The first bytes of codes with two or three bytes, and how many they have. A byte which has an entry of its own is not one of them.
        private readonly Dictionary<int, int> _lengths = new Dictionary<int, int>();
        private HashSet<string> _prefixes = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The ones of the file and the <see cref="Added"/> ones.</summary>
        public IReadOnlyDictionary<int, string> Entries => _entries;

        /// <summary>Only the ones which belong into the file.</summary>
        public IReadOnlyDictionary<int, string> FileEntries => _own;
        private readonly SortedDictionary<int, string> _own = new SortedDictionary<int, string>();

        /// <summary>More entries which only exist in the open ROM. A code of the file goes first.</summary>
        public IReadOnlyDictionary<int, string> Added
        {
            get => _added;
            set
            {
                _added = value ?? new Dictionary<int, string>();
                Merge();
            }
        }
        private IReadOnlyDictionary<int, string> _added = new Dictionary<int, string>();

        private void Merge()
        {
            _entries.Clear();
            foreach (var entry in _own.Concat(_added))
                if (!_entries.ContainsKey(entry.Key)) _entries.Add(entry.Key, entry.Value);
            Rebuild();
        }
        public event EventHandler Changed;

        public bool Contains(int code) => _entries.ContainsKey(code);

        public void Replace(IEnumerable<KeyValuePair<int, string>> entries)
        {
            _own.Clear();
            foreach (var entry in entries)
                if (!_own.ContainsKey(entry.Key)) _own.Add(entry.Key, entry.Value);
            Merge();
        }

        private void Rebuild()
        {
            _codes = new Dictionary<string, int>(StringComparer.Ordinal);
            _prefixes = new HashSet<string>(StringComparer.Ordinal);
            _lengths.Clear();
            foreach (int code in _entries.Keys.Where(code => code > 0xFF))
            {
                int length = LengthOf(code), first = code >> 8 * (length - 1);
                if (!_entries.ContainsKey(first)) _lengths[first] = Math.Max(length, _lengths.TryGetValue(first, out int known) ? known : 0);
            }
            foreach (var entry in _entries)
            {
                string symbol = Symbol(entry.Value);
                if (symbol.Length == 0) continue;
                // The lowest code wins when a symbol is listed twice.
                if (!_codes.ContainsKey(symbol)) _codes.Add(symbol, entry.Key);
                for (int i = 1; i < symbol.Length; i++) _prefixes.Add(symbol.Substring(0, i));
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private static string Symbol(string value) =>
            value.Length > NewLineHint.Length && value.EndsWith(NewLineHint, StringComparison.Ordinal)
                ? value.Substring(0, value.Length - NewLineHint.Length)
                : value;

        public string Decode(byte[] bytes)
        {
            var text = new StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                int code = ReadCode(bytes, ref i);
                text.Append(_entries.TryGetValue(code, out string symbol) && symbol.Length > 0 && _codes[Symbol(symbol)] == code
                    ? Symbol(symbol)
                    : Unknown(code));
            }
            return text.ToString();
        }

        /// <summary>Reads the code at a position, and moves the position to its last byte.</summary>
        private int ReadCode(byte[] bytes, ref int position)
        {
            int code = bytes[position];
            if (!_lengths.TryGetValue(code, out int length) || position + length > bytes.Length) return code;
            for (int i = 1; i < length; i++) code = code << 8 | bytes[++position];
            return code;
        }

        /// <summary>How many bytes a code has.</summary>
        public static int LengthOf(int code) => code > 0xFFFF ? 3 : code > 0xFF ? 2 : 1;

        /// <summary>How a code without a symbol is written, so that it survives being edited.</summary>
        public static string Unknown(int code) => "<$" + code.ToString("X" + LengthOf(code) * 2) + ">";

        private static bool TryUnknown(string text, int start, out int code, out int length)
        {
            code = 0;
            length = 0;
            if (start + 1 >= text.Length || text[start] != '<' || text[start + 1] != '$') return false;
            int end = text.IndexOf('>', start);
            int digits = end - start - 2;
            if (digits != 2 && digits != 4 && digits != 6) return false;
            length = end - start + 1;
            return int.TryParse(text.Substring(start + 2, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code);
        }

        /// <summary>Encodes text. Throws <see cref="FormatException"/> when there is a character the game does not have.</summary>
        public byte[] Encode(string text)
        {
            var bytes = new List<byte>();
            int start = 0;
            while (start < text.Length)
            {
                if (TryUnknown(text, start, out int code, out int length))
                {
                    Append(bytes, code);
                    start += length;
                    continue;
                }

                length = 1;
                while (start + length <= text.Length)
                {
                    string part = text.Substring(start, length);
                    if (_codes.TryGetValue(part, out code)) break;
                    if (!_prefixes.Contains(part)) throw Unsupported(text, start);
                    length++;
                }
                if (start + length > text.Length) throw Unsupported(text, start);
                Append(bytes, code);
                start += length;
            }
            return bytes.ToArray();
        }

        /// <summary>
        /// Encodes an edited text. Different codes can have the same text, such as one tile with two dots and two tiles with one.
        /// Where the text is still the same as before, the codes stay the same as well.
        /// </summary>
        public byte[] Encode(string text, byte[] before)
        {
            var bytes = Encode(text);
            // The codes as they are, and the ones which their text would become.
            var old = Split(before).Select(code => new { Code = code, Typed = Split(Encode(Decode(ToBytes(code)))) }).ToList();
            if (old.All(o => o.Typed.Count == 1 && o.Typed[0] == o.Code)) return bytes;

            var typed = old.SelectMany(o => o.Typed).ToList();
            var codes = Split(bytes);
            var places = Match(typed, codes);
            var kept = new Dictionary<int, int>();
            int at = 0;
            foreach (var code in old)
            {
                int first = at, count = code.Typed.Count;
                at += count;
                if (places[first] >= 0 && Enumerable.Range(0, count).All(i => places[first + i] == places[first] + i)) kept[places[first]] = first;
            }

            var starts = new Dictionary<int, int>();
            at = 0;
            for (int i = 0; i < old.Count; at += old[i++].Typed.Count) starts[at] = i;
            var result = new List<byte>();
            for (int i = 0; i < codes.Count;)
            {
                if (kept.TryGetValue(i, out int first))
                {
                    var code = old[starts[first]];
                    Append(result, code.Code);
                    i += code.Typed.Count;
                }
                else Append(result, codes[i++]);
            }
            return result.ToArray();
        }

        private static byte[] ToBytes(int code)
        {
            var bytes = new List<byte>();
            Append(bytes, code);
            return bytes.ToArray();
        }

        private List<int> Split(byte[] bytes)
        {
            var codes = new List<int>();
            for (int i = 0; i < bytes.Length; i++)
                codes.Add(ReadCode(bytes, ref i));
            return codes;
        }

        /// <summary>Finds what two lists have in common. Returns the place in the second list for everything in the first, or -1.</summary>
        private static int[] Match(List<int> first, List<int> second)
        {
            var places = Enumerable.Repeat(-1, first.Count).ToArray();
            int start = 0, end = 0;
            while (start < first.Count && start < second.Count && first[start] == second[start])
            {
                places[start] = start;
                start++;
            }
            while (end < first.Count - start && end < second.Count - start && first[first.Count - 1 - end] == second[second.Count - 1 - end])
            {
                places[first.Count - 1 - end] = second.Count - 1 - end;
                end++;
            }

            int rows = first.Count - start - end, columns = second.Count - start - end;
            var length = new int[rows + 1, columns + 1];
            for (int i = rows - 1; i >= 0; i--)
                for (int j = columns - 1; j >= 0; j--)
                    length[i, j] = first[start + i] == second[start + j] ? length[i + 1, j + 1] + 1 : Math.Max(length[i + 1, j], length[i, j + 1]);
            for (int i = 0, j = 0; i < rows && j < columns;)
            {
                if (first[start + i] == second[start + j])
                    places[start + i++] = start + j++;
                else if (length[i + 1, j] >= length[i, j + 1]) i++;
                else j++;
            }
            return places;
        }

        private static FormatException Unsupported(string text, int start)
        {
            string part = text[start] == '<' ? text.Substring(start, Math.Min(16, text.Length - start)) : text.Substring(start, 1);
            return new FormatException($"“{part}” is not in the font table.");
        }

        private static void Append(List<byte> bytes, int code)
        {
            for (int i = LengthOf(code) - 1; i >= 0; i--) bytes.Add((byte)(code >> 8 * i));
        }

        public static List<KeyValuePair<int, string>> Parse(byte[] file)
        {
            int skip = file.Length >= 3 && file[0] == 0xEF && file[1] == 0xBB && file[2] == 0xBF ? 3 : 0;
            var entries = new List<KeyValuePair<int, string>>();
            var lines = FileEncoding.GetString(file, skip, file.Length - skip).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Length == 0) continue;
                int equals = line.IndexOf('=');
                if (equals < 1 || !int.TryParse(line.Substring(0, equals), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code))
                    throw new FormatException($"Line {i + 1} of the font table is not valid: {line}");
                entries.Add(new KeyValuePair<int, string>(code, line.Substring(equals + 1)));
            }
            return entries;
        }

        public static byte[] Format(IEnumerable<KeyValuePair<int, string>> entries) =>
            FileEncoding.GetBytes(string.Join("\r\n", entries.Select(e => $"{e.Key:X2}={e.Value}")));

        public void Load(string path) => Replace(Parse(File.ReadAllBytes(path)));
    }
}
