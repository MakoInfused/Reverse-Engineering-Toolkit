using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>A command in a script, or some bytes between the scripts which no script uses.</summary>
    public sealed class ScriptLine
    {
        private readonly ScriptFormat _format;
        private Dictionary<ScriptArgumentFormat, ScriptLine> _targets = new Dictionary<ScriptArgumentFormat, ScriptLine>();

        internal ScriptLine(ScriptFormat format, ScriptCommandFormat command, byte[] bytes)
        {
            _format = format;
            Command = command;
            Bytes = bytes;
        }

        /// <summary>Null for bytes which are not a command.</summary>
        public ScriptCommandFormat Command { get; }

        /// <summary>As they are in the ROM. Jumps are only right after everything has its address.</summary>
        public byte[] Bytes { get; private set; }

        /// <summary>The address in the bank.</summary>
        public int Address { get; internal set; }
        public ScriptHome Home { get; internal set; }

        /// <summary>Nothing leads to this command, so it never runs.</summary>
        public bool IsUnused { get; internal set; }

        /// <summary>A name which the user gave to this place, or null.</summary>
        public string Name { get; set; }

        /// <summary>Whatever the library has to remember about this command. Copies have it as well.</summary>
        public object Tag { get; internal set; }
        public bool Ends => Command?.Ends ?? true;
        public int Length => Bytes.Length;

        /// <summary>The arguments which this command has with its current values.</summary>
        public IEnumerable<ScriptArgumentFormat> Arguments => Command == null ? Enumerable.Empty<ScriptArgumentFormat>() : Command.Arguments.Where(Has);
        private bool Has(ScriptArgumentFormat argument) => argument.Unless == null || argument.Unless.Sources.All(Has) && !argument.Unless.Sources.All(s => argument.Unless.Values.Contains(Get(s)));

        /// <summary>Where the command can jump to.</summary>
        public IEnumerable<KeyValuePair<ScriptArgumentFormat, ScriptLine>> Targets => _targets;
        public ScriptLine GetTarget(ScriptArgumentFormat argument) => _targets.TryGetValue(argument, out var line) ? line : null;

        public long Get(ScriptArgumentFormat argument) => ReadRaw(argument) >> argument.FirstBit & argument.LargestNumber;

        private long ReadRaw(ScriptArgumentFormat argument) =>
            HexConvert.ReadNumber(Bytes.Skip(_format.CodeLength + argument.Position).Take(argument.Length).ToArray(), _format.Endian);

        /// <summary>Changes a value. The command can get longer or shorter by that.</summary>
        public void Set(ScriptArgumentFormat argument, long value)
        {
            if (value < 0 || value > argument.LargestNumber) throw new ArgumentOutOfRangeException(nameof(value));
            var before = Arguments.ToList();
            long mask = argument.LargestNumber << argument.FirstBit;
            Write(argument, ReadRaw(argument) & ~mask | value << argument.FirstBit);
            if (argument.IsJump) _targets.Remove(argument);
            Fit();
            // Arguments which are only there now.
            foreach (var added in Arguments.Where(a => a.Default != null && !before.Contains(a)).ToList()) Set(added, added.ToBits(added.Default.Value));
        }

        /// <param name="target">Null for the value without a jump.</param>
        public void SetTarget(ScriptArgumentFormat argument, ScriptLine target)
        {
            if (target != null) _targets[argument] = target;
            else Set(argument, Math.Min(Get(argument), argument.NoJump ?? 0));
        }

        internal void Write(ScriptArgumentFormat argument, long raw) =>
            HexConvert.WriteNumber(raw, argument.Length, _format.Endian).CopyTo(Bytes, _format.CodeLength + argument.Position);

        private void Fit()
        {
            int length = LengthOf(_format, Arguments);
            foreach (var lost in _targets.Keys.Where(a => !Has(a)).ToList()) _targets.Remove(lost);
            if (length == Bytes.Length) return;
            var bytes = Bytes;
            Array.Resize(ref bytes, length);
            Bytes = bytes;
        }

        private static int LengthOf(ScriptFormat format, IEnumerable<ScriptArgumentFormat> arguments) =>
            format.CodeLength + arguments.Select(a => a.Position + a.Length).DefaultIfEmpty(0).Max();

        /// <summary>A copy with the same jumps.</summary>
        public ScriptLine Clone() => new ScriptLine(_format, Command, (byte[])Bytes.Clone())
        {
            Address = Address,
            Home = Home,
            IsUnused = IsUnused,
            Tag = Tag,
            _targets = new Dictionary<ScriptArgumentFormat, ScriptLine>(_targets)
        };

        /// <summary>A new command where everything is 0. Jumps go to the given line.</summary>
        public static ScriptLine Create(ScriptFormat format, ScriptCommandFormat command, ScriptLine target)
        {
            var bytes = new byte[format.CodeLength + command.Arguments.Select(a => a.Position + a.Length).DefaultIfEmpty(0).Max()];
            HexConvert.WriteNumber(command.Code, format.CodeLength, format.Endian).CopyTo(bytes, 0);
            var line = new ScriptLine(format, command, bytes);
            foreach (var argument in command.Arguments)
            {
                if (argument.IsJump && target != null && argument.NoJump == null) line._targets[argument] = target;
                else if (argument.Default != null) line.Set(argument, argument.ToBits(argument.Default.Value));
                else if (argument.Minimum > 0) line.Set(argument, argument.Minimum.Value);
                else if (argument.Type == ScriptArgumentType.Choice && argument.ChoiceList.Count > 0) line.Set(argument, argument.ChoiceList[0].Key);
            }
            line.Fit();
            return line;
        }

        /// <summary>Reads the command at the start of some bytes.</summary>
        /// <returns>Null when it is not a known command, or not complete.</returns>
        public static ScriptLine Read(ScriptFormat format, byte[] data, int at, int end)
        {
            if (at < 0 || at + format.CodeLength > end) return null;
            int code = (int)HexConvert.ReadNumber(data.Skip(at).Take(format.CodeLength).ToArray(), format.Endian);
            if (!format.ByCode.TryGetValue(code, out var command)) return null;
            int most = format.CodeLength + command.Arguments.Select(a => a.Position + a.Length).DefaultIfEmpty(0).Max();
            // Enough bytes for the longest form. The values decide how many of them belong to the command.
            var bytes = new byte[most];
            Array.Copy(data, at, bytes, 0, Math.Min(most, end - at));
            var line = new ScriptLine(format, command, bytes);
            line.Fit();
            return at + line.Length > end ? null : line;
        }

        /// <summary>The address which a jump leads to, or -1 when its value means something else.</summary>
        internal int FindTarget(ScriptArgumentFormat argument)
        {
            long value = Get(argument);
            if (argument.NoJump != null && value <= argument.NoJump) return -1;
            if (argument.Type == ScriptArgumentType.Address) return (int)value;
            if (_format.HasNegativeSkips && value > argument.LargestNumber / 2) value -= argument.LargestNumber + 1;
            return Address + (_format.SkipsFromEnd ? Length : 0) + (int)value;
        }

        /// <summary>The value for the jump to a line, or null when it is too far away.</summary>
        internal long? FindValue(ScriptArgumentFormat argument, ScriptLine target)
        {
            if (argument.Type == ScriptArgumentType.Address) return target.Address;
            long value = target.Address - Address - (_format.SkipsFromEnd ? Length : 0), limit = argument.LargestNumber;
            if (_format.HasNegativeSkips)
            {
                if (value < -(limit + 1) / 2 || value > limit / 2) return null;
                return value < 0 ? value + limit + 1 : value;
            }
            return value < 0 || value > limit || argument.NoJump != null && value <= argument.NoJump ? (long?)null : value;
        }
    }

    /// <summary>A pointer to the start of a script.</summary>
    public sealed class ScriptEntry
    {
        /// <summary>The table it is from, or null for a pointer in the program.</summary>
        public ScriptTableFormat Table { get; internal set; }

        /// <summary>The number in the table, or in the list of pointers.</summary>
        public int Index { get; internal set; }
        public string Name { get; internal set; }

        /// <summary>The script. Null when the pointer does not lead to one.</summary>
        public ScriptLine Start { get; set; }
        internal int Address { get; set; }
        public override string ToString() => Table == null ? Name : $"{Table.Name} {Index:X2}";
    }

    /// <summary>A stretch of commands which belongs together: a script, or a part which only other scripts use.</summary>
    public sealed class ScriptHome
    {
        public ScriptLine Start { get; internal set; }

        /// <summary>The scripts which start here. Empty for a part.</summary>
        public List<ScriptEntry> Entries { get; } = new List<ScriptEntry>();
        public bool IsPart => Entries.Count == 0;

        /// <summary>A part which only one script uses, so it is as much its own as the rest.</summary>
        public bool IsPrivate { get; internal set; }

        /// <summary>Counts the shared parts from 1, in the order of their addresses.</summary>
        public int PartNumber { get; internal set; }

        /// <summary>The name which the user gave to a shared part, or the usual one.</summary>
        public string Name => Start.Name ?? UsualName ?? $"Shared part {PartNumber}";
        internal string UsualName { get; set; }
        internal HashSet<ScriptLine> Reach { get; set; }
    }

    /// <summary>What a script runs in one stretch: its own commands, or some of another one.</summary>
    public sealed class ScriptSection
    {
        public ScriptHome Home { get; internal set; }

        /// <summary>False when other scripts use it as well.</summary>
        public bool IsOwn { get; internal set; }
        public List<ScriptLine> Lines { get; } = new List<ScriptLine>();

        /// <summary>The place of the first command in its home, from 1.</summary>
        public int FirstNumber { get; internal set; }
    }
}
