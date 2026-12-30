using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace HexTools.Core
{
    public enum ScriptArgumentType
    {
        Number,

        /// <summary>The number of an item in a list of the <see cref="DefinitionCatalog"/>.</summary>
        List,

        /// <summary>One of the <see cref="ScriptArgumentFormat.Choices"/>.</summary>
        Choice,
        Check,

        /// <summary>A jump which is stored as a distance.</summary>
        Skip,

        /// <summary>A jump which is stored as an address in the same bank.</summary>
        Address
    }

    /// <summary>What a number of a command stands for, such as one of the sounds of the game.</summary>
    public sealed class ScriptValueFormat
    {
        [JsonConverter(typeof(HexNumberConverter))] public int Number { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
    }

    /// <summary>A value of a command: where it is, and how it is shown.</summary>
    public sealed class ScriptArgumentFormat
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public ScriptArgumentType Type { get; set; }

        /// <summary>Bytes.</summary>
        public int Length { get; set; } = 1;

        /// <summary>The first byte, counted from the end of the command number. Without it, the argument is behind the one before.</summary>
        public int? Offset { get; set; }

        /// <summary>The bits which belong to it, such as "0-6" or "7". Others can use the rest of the same bytes.</summary>
        public string Bits { get; set; }
        public long? Minimum { get; set; }
        public long? Maximum { get; set; }

        /// <summary>The value for a new command. Otherwise it is the smallest one.</summary>
        public long? Default { get; set; }

        /// <summary>Shown behind the number, such as "frames".</summary>
        public string Unit { get; set; }
        public bool IsHex { get; set; }

        /// <summary>The number can be negative.</summary>
        public bool Signed { get; set; }
        public string ItemSource { get; set; }

        /// <summary>Names for some of the numbers. For a <see cref="ScriptArgumentType.Choice"/> these are all of them.</summary>
        public Dictionary<string, string> Choices { get; set; }

        /// <summary>The name of a list in <see cref="ScriptFormat.Values"/> which explains the numbers. Numbers which are not in it can be used as well.</summary>
        public string Values { get; set; }

        /// <summary>This number is not worth mentioning in the list of commands, such as 0 for "None".</summary>
        public long? Usual { get; set; }

        /// <summary>For jumps: values up to this one have another meaning, and do not lead anywhere.</summary>
        public int? NoJump { get; set; }

        /// <summary>For jumps: what the values without a jump mean.</summary>
        public string NoJumpName { get; set; }

        /// <summary>The argument is only there when another one, by its name, is not one of these numbers.</summary>
        public ScriptCondition Unless { get; set; }

        [JsonIgnore] public bool IsJump => Type == ScriptArgumentType.Skip || Type == ScriptArgumentType.Address;
        [JsonIgnore] internal int Position { get; set; }
        [JsonIgnore] internal int FirstBit { get; set; }
        [JsonIgnore] internal int BitCount { get; set; }
        [JsonIgnore] public long LargestNumber => (1L << BitCount) - 1;
        [JsonIgnore] internal List<KeyValuePair<long, string>> ChoiceList { get; set; }

        [JsonIgnore] internal IReadOnlyList<ScriptValueFormat> Known { get; set; }

        public string FindChoice(long value) => ChoiceList.FirstOrDefault(c => c.Key == value).Value ?? FindValue(value)?.Name;

        /// <summary>What is known about a number, or null.</summary>
        public ScriptValueFormat FindValue(long value) => Known?.FirstOrDefault(v => v.Number == value);
        public IReadOnlyList<KeyValuePair<long, string>> AllChoices => ChoiceList;

        /// <summary>The number as it is shown, from the bits in the ROM, and the other way round.</summary>
        public long ToNumber(long bits) => Signed && bits > LargestNumber / 2 ? bits - LargestNumber - 1 : bits;
        public long ToBits(long number) => number < 0 ? number + LargestNumber + 1 : number;

        internal void Prepare(ref int next)
        {
            Position = Offset ?? next;
            next = Math.Max(next, Position + Length);
            FirstBit = 0;
            BitCount = Length * 8;
            if (!string.IsNullOrEmpty(Bits))
            {
                var parts = Bits.Split('-').Select(int.Parse).ToArray();
                FirstBit = parts[0];
                BitCount = parts[parts.Length - 1] - parts[0] + 1;
                if (BitCount < 1 || FirstBit + BitCount > Length * 8) throw new FormatException($"The bits {Bits} of “{Name}” are not in its {Length} byte(s).");
            }
            ChoiceList = (Choices ?? new Dictionary<string, string>()).Select(c => new KeyValuePair<long, string>(HexConvert.ToInt(c.Key), c.Value)).ToList();
            if (IsJump && !string.IsNullOrEmpty(Bits)) throw new FormatException($"“{Name}” is a jump, so it has to use whole bytes.");
        }
    }

    public sealed class ScriptCondition
    {
        public string Argument { get; set; }
        public List<string> Is { get; set; }

        /// <summary>More arguments which have to be one of these numbers as well.</summary>
        public List<string> And { get; set; } = new List<string>();
        [JsonIgnore] internal List<ScriptArgumentFormat> Sources { get; set; }
        [JsonIgnore] internal HashSet<long> Values { get; set; }
    }

    /// <summary>A command of a script.</summary>
    public sealed class ScriptCommandFormat
    {
        [JsonConverter(typeof(HexNumberConverter))] public int Code { get; set; }
        public string Name { get; set; }

        /// <summary>For sorting the commands when one is added.</summary>
        public string Group { get; set; }
        public string Description { get; set; }

        /// <summary>Nothing after this command runs, unless something jumps there.</summary>
        public bool Ends { get; set; }

        /// <summary>The values are part of code which only works in its original place, so a new command always has the same ones.</summary>
        [JsonIgnore] public bool IsFixed { get; internal set; }

        /// <summary>The purpose of the command is not known yet.</summary>
        public bool IsUnknown { get; set; }
        public List<ScriptArgumentFormat> Arguments { get; set; } = new List<ScriptArgumentFormat>();

        /// <summary>"Send" or "Wait" for commands with which two scripts wait for each other. Their first argument is the number of the signal.</summary>
        public string Signal { get; set; }

        /// <summary>A change of the program which this command needs, because the game does not know it, for <see cref="ScriptLibrary.Prepare"/>.</summary>
        public string Needs { get; set; }
        public override string ToString() => Name;
    }

    /// <summary>A list of scripts: a table of pointers in the same bank.</summary>
    public sealed class ScriptTableFormat
    {
        public string Name { get; set; }

        /// <summary>The address in the bank.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Address { get; set; }
        [JsonConverter(typeof(HexNumberConverter))] public int Count { get; set; }
    }

    /// <summary>A pointer somewhere in the program.</summary>
    public sealed class ScriptPointerFormat
    {
        public string Name { get; set; }
        [JsonConverter(typeof(HexNumberConverter))] public int Offset { get; set; }
    }

    /// <summary>
    /// Describes the scripts of a game which are lists of commands: a number for the command, and its arguments behind it.
    /// It comes from a JSON file. Nothing here knows a certain game.
    /// </summary>
    public sealed class ScriptFormat
    {
        /// <summary>How the ROM is divided into banks.</summary>
        public BankLayout Banks { get; set; } = new BankLayout();

        /// <summary>The bank which all of these scripts are in at first.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Bank { get; set; }

        /// <summary>Where the program has the number of the bank. Without these the scripts cannot be moved.</summary>
        public List<string> BankBytes { get; set; } = new List<string>();

        /// <summary>The part of the bank which has the scripts, as addresses. The end is the first address behind it.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Start { get; set; }
        [JsonConverter(typeof(HexNumberConverter))] public int End { get; set; }

        /// <summary>Everything from here on moves together with the scripts, for example the tables. Same as the start when it is 0.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int CopyFrom { get; set; }
        public List<ScriptTableFormat> Tables { get; set; } = new List<ScriptTableFormat>();
        public List<ScriptPointerFormat> Pointers { get; set; } = new List<ScriptPointerFormat>();

        /// <summary>Names for the parts which several scripts share, in the order of their addresses. Only used when there are as many parts as names.</summary>
        public List<string> PartNames { get; set; } = new List<string>();

        /// <summary>Lists which explain the numbers of the arguments, by their names.</summary>
        public Dictionary<string, List<ScriptValueFormat>> Values { get; set; } = new Dictionary<string, List<ScriptValueFormat>>();

        /// <summary>Bytes of a command number.</summary>
        public int CodeLength { get; set; } = 1;
        public Endian Endian { get; set; } = Endian.Little;
        public int PointerLength { get; set; } = 2;

        /// <summary>True when distances are counted from the end of the command, otherwise from its start.</summary>
        public bool SkipsFromEnd { get; set; }

        /// <summary>True when jumps can go back.</summary>
        public bool HasNegativeSkips { get; set; }

        /// <summary>A command which always jumps to its argument, an address. Used when a distance gets too long.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int? LongJump { get; set; }

        /// <summary>The signal which is there at the start, so that nobody has to send it.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int? FirstSignal { get; set; }
        public List<ScriptCommandFormat> Commands { get; set; } = new List<ScriptCommandFormat>();

        [JsonIgnore] internal Dictionary<int, ScriptCommandFormat> ByCode { get; private set; }
        [JsonIgnore] internal List<int> BankOffsets { get; private set; }
        [JsonIgnore] internal ScriptCommandFormat LongJumpCommand { get; private set; }
        [JsonIgnore] internal int CopyStart => CopyFrom == 0 ? Start : CopyFrom;

        /// <exception cref="FormatException">Something in the file makes no sense.</exception>
        public static ScriptFormat Parse(string text)
        {
            var format = JsonConvert.DeserializeObject<ScriptFormat>(text) ?? throw new FormatException("The file is empty.");
            format.Prepare();
            return format;
        }

        public void Prepare()
        {
            if (Commands == null || Commands.Count == 0) throw new FormatException("There are no commands.");
            if (End <= Start || Start < Banks.Window || End > Banks.WindowEnd) throw new FormatException("The scripts have to be inside of their bank.");
            ByCode = new Dictionary<int, ScriptCommandFormat>();
            foreach (var command in Commands)
            {
                if (ByCode.ContainsKey(command.Code)) throw new FormatException($"The command {command.Code:X2} is there twice.");
                if (string.IsNullOrEmpty(command.Name))
                {
                    command.Name = $"Unknown {command.Code.ToString("X" + CodeLength * 2)}";
                    command.IsUnknown = true;
                }
                int next = 0;
                foreach (var argument in command.Arguments)
                {
                    argument.Prepare(ref next);
                    if (argument.Values != null)
                        argument.Known = Values.TryGetValue(argument.Values, out var known) ? known : throw new FormatException($"{command.Name}: there is no list “{argument.Values}”.");
                    if (argument.Unless == null) continue;
                    argument.Unless.Sources = argument.Unless.And.Prepend(argument.Unless.Argument).Select(name => command.Arguments.TakeWhile(a => a != argument).FirstOrDefault(a => a.Name == name)
                        ?? throw new FormatException($"{command.Name}: “{argument.Name}” depends on an argument which is not in front of it.")).ToList();
                    argument.Unless.Values = new HashSet<long>(argument.Unless.Is.Select(v => (long)HexConvert.ToInt(v)));
                }
                ByCode.Add(command.Code, command);
            }
            BankOffsets = BankBytes.Select(HexConvert.ToInt).ToList();
            LongJumpCommand = null;
            if (LongJump == null) return;
            if (!ByCode.TryGetValue(LongJump.Value, out var jump) || !jump.Ends || jump.Arguments.Count != 1 || jump.Arguments[0].Type != ScriptArgumentType.Address)
                throw new FormatException("The long jump has to be a command with an address, which ends the commands before it.");
            LongJumpCommand = jump;
        }
    }
}
