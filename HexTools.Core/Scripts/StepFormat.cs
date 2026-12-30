using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace HexTools.Core
{
    /// <summary>A value inside of the code of a step.</summary>
    public sealed class StepArgumentFormat
    {
        public string Name { get; set; }
        public string Description { get; set; }

        /// <summary>A jump of the type <see cref="ScriptArgumentType.Address"/> is the number of another step in the list.</summary>
        public ScriptArgumentType Type { get; set; }
        public int Length { get; set; } = 1;
        public string Bits { get; set; }
        public long? Minimum { get; set; }
        public long? Maximum { get; set; }
        public long? Default { get; set; }
        public string Unit { get; set; }
        public bool IsHex { get; set; }
        public string ItemSource { get; set; }
        public Dictionary<string, string> Choices { get; set; }

        /// <summary>The name of a list in <see cref="StepFormat.Values"/> which explains the numbers.</summary>
        public string Values { get; set; }

        /// <summary>Where it is, counted from the start of the step in the game.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int? Offset { get; set; }

        /// <summary>Where it is in <see cref="StepCommandFormat.Code"/>.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int? CodeOffset { get; set; }
        [JsonIgnore] internal ScriptArgumentFormat Shown { get; set; }
        [JsonIgnore] internal bool IsJump => Type == ScriptArgumentType.Address;
    }

    /// <summary>
    /// A step: a piece of code of the game which does one thing. Only its place and the places of its values are known here, never the code itself.
    /// </summary>
    public sealed class StepCommandFormat
    {
        /// <summary>A number of its own, for the ROM. For steps of the game this is usually the first address.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Id { get; set; }
        public string Name { get; set; }
        public string Group { get; set; }
        public string Description { get; set; }

        /// <summary>Where the game has this step. It can have several which only differ by their values.</summary>
        public List<string> Addresses { get; set; } = new List<string>();

        /// <summary>The bytes of the step in the game.</summary>
        public int Length { get; set; }

        /// <summary>The checksum of these bytes without the values, see <see cref="StepFormat.Checksum"/>. Another one means that a patch has changed the step.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Check { get; set; }

        /// <summary>The step also works in another bank. Only then it can have other values than the ones of the game.</summary>
        public bool CanCopy { get; set; }

        /// <summary>Code which does the same and works in any bank, for steps which cannot be copied or which the game does not have.</summary>
        public string Code { get; set; }

        /// <summary>The step only works at this place of a script, counted from 1.</summary>
        public int? Place { get; set; }
        public bool Ends { get; set; }

        /// <summary>A change of the program outside of the scripts which this step needs, for <see cref="StepLibrary.Prepare"/>.</summary>
        public string Needs { get; set; }

        /// <summary>For a step which is a whole script: the <see cref="Id"/> of the commands it becomes when the script is converted. It stays as it is without them.</summary>
        public List<string> Commands { get; set; } = new List<string>();
        public List<StepArgumentFormat> Arguments { get; set; } = new List<StepArgumentFormat>();

        [JsonIgnore] internal List<int> Offsets { get; set; }
        [JsonIgnore] internal byte[] CodeBytes { get; set; }
        [JsonIgnore] internal List<StepCommandFormat> Parts { get; set; }
        [JsonIgnore] internal ScriptCommandFormat Shown { get; set; }
    }

    /// <summary>
    /// The code which runs changed scripts. It belongs to the game. What it finds in its bank:
    /// a table with 4 bytes for every script (the address of its list, 0 for none, and the pointer the game had there), and for every list the number of
    /// steps in one byte, and 5 bytes for each step: its address with the bank, and its <see cref="StepCommandFormat.Id"/>.
    /// </summary>
    public sealed class StepRoutineFormat
    {
        /// <summary>The code at the start of the bank, in hexadecimal.</summary>
        public string Code { get; set; }

        /// <summary>The places in the code which need the number of the bank.</summary>
        public List<string> BankAt { get; set; } = new List<string>();

        /// <summary>The address of the table in the bank.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Table { get; set; }

        /// <summary>A jump to the code from the bank of the game, and the place in it for the number of the bank.</summary>
        public string Hook { get; set; }
        [JsonConverter(typeof(HexNumberConverter))] public int HookBankAt { get; set; }

        [JsonIgnore] internal byte[] CodeBytes { get; set; }
        [JsonIgnore] internal byte[] HookBytes { get; set; }
        [JsonIgnore] internal List<int> BankOffsets { get; set; }
    }

    /// <summary>
    /// Describes scripts which are not data but lists of code: a table has a pointer for each of them, which leads to a short piece of code
    /// with a list of 16 bit addresses behind it. The game goes through the addresses one after the other. Comes from a JSON file.
    /// </summary>
    public sealed class StepFormat
    {
        public BankLayout Banks { get; set; } = new BankLayout();
        [JsonConverter(typeof(HexNumberConverter))] public int Bank { get; set; }
        public string TableName { get; set; } = "Script";

        /// <summary>The table of the pointers, as an address of the bank.</summary>
        [JsonConverter(typeof(HexNumberConverter))] public int Table { get; set; }
        [JsonConverter(typeof(HexNumberConverter))] public int Count { get; set; }

        /// <summary>The bytes in front of a list, and their checksum. A script without them is one piece of code.</summary>
        public int HeadLength { get; set; }
        [JsonConverter(typeof(HexNumberConverter))] public int HeadCheck { get; set; }

        /// <summary>Missing when a game has nothing for running changed scripts. Then only values can be changed.</summary>
        public StepRoutineFormat Routine { get; set; }
        public List<StepCommandFormat> Steps { get; set; } = new List<StepCommandFormat>();

        /// <summary>Names for numbers. A list can be empty when the program fills it, see <c>ScriptEditor.FindValues</c>.</summary>
        public Dictionary<string, List<ScriptValueFormat>> Values { get; set; } = new Dictionary<string, List<ScriptValueFormat>>();

        [JsonIgnore] public ScriptFormat Shown { get; private set; }

        public static StepFormat Parse(string text)
        {
            var format = JsonConvert.DeserializeObject<StepFormat>(text) ?? throw new FormatException("The file is empty.");
            format.Prepare();
            return format;
        }

        /// <summary>CRC-16 (CCITT) of some bytes, where those of the values count as 0.</summary>
        public static int Checksum(byte[] data, int at, int length, IEnumerable<KeyValuePair<int, int>> values)
        {
            var skip = new HashSet<int>(values.SelectMany(v => Enumerable.Range(v.Key, v.Value)));
            int crc = 0xFFFF;
            for (int i = 0; i < length; i++)
            {
                crc ^= (skip.Contains(i) ? 0 : data[at + i]) << 8;
                for (int bit = 0; bit < 8; bit++) crc = (crc & 0x8000) != 0 ? (crc << 1 ^ 0x1021) & 0xFFFF : crc << 1 & 0xFFFF;
            }
            return crc;
        }

        private void Prepare()
        {
            if (Steps == null || Steps.Count == 0) throw new FormatException("There are no steps.");
            foreach (var step in Steps)
            {
                step.Parts = step.Commands.Select(HexConvert.ToInt).Select(id => Steps.FirstOrDefault(s => s.Id == id) ?? throw new FormatException($"“{step.Name}” becomes the step {id:X4}, which does not exist.")).ToList();
                step.Offsets = step.Addresses.Select(HexConvert.ToInt).ToList();
                step.CodeBytes = string.IsNullOrEmpty(step.Code) ? null : HexConvert.FromHexString(step.Code);
                if (step.Offsets.Count == 0 && step.CodeBytes == null) throw new FormatException($"“{step.Name}” has no address and no code.");
                foreach (var argument in step.Arguments)
                {
                    if (step.Offsets.Count > 0 && argument.Offset == null || step.CodeBytes != null && argument.CodeOffset == null) throw new FormatException($"{step.Name}: “{argument.Name}” has no offset.");
                    argument.Shown = new ScriptArgumentFormat
                    {
                        Name = argument.Name, Description = argument.Description, Type = argument.Type, Length = argument.Length, Bits = argument.Bits, Minimum = argument.Minimum,
                        Maximum = argument.Maximum, Default = argument.Default, Unit = argument.Unit, IsHex = argument.IsHex, ItemSource = argument.ItemSource, Choices = argument.Choices, Values = argument.Values
                    };
                    if (argument.IsJump) argument.Shown.Length = 2;
                }
                // Arguments of the same bytes share them in the command as well.
                int position = 0;
                foreach (var bytes in step.Arguments.GroupBy(a => a.Offset ?? a.CodeOffset))
                {
                    foreach (var argument in bytes) argument.Shown.Offset = position;
                    position += bytes.Max(a => a.Shown.Length);
                }
                step.Shown = new ScriptCommandFormat
                {
                    Code = step.Id, Name = step.Name, Group = step.Group, Description = step.Description + (step.Place == null ? "" : $" Only works as command {step.Place} of a script."),
                    Ends = step.Ends, IsFixed = step.Arguments.Count > 0 && !step.CanCopy && step.CodeBytes == null, Arguments = step.Arguments.Select(a => a.Shown).ToList()
                };
            }
            if (Routine != null)
            {
                Routine.CodeBytes = HexConvert.FromHexString(Routine.Code);
                Routine.HookBytes = HexConvert.FromHexString(Routine.Hook);
                Routine.BankOffsets = Routine.BankAt.Select(HexConvert.ToInt).ToList();
                if (Routine.Table < Banks.Window + Routine.CodeBytes.Length + 4) throw new FormatException("The table of the routine has to be behind its code.");
            }
            // The same description as for scripts of commands, so that both can be shown in the same way. The bytes are never written to the ROM.
            Shown = new ScriptFormat { Banks = Banks, Bank = Bank, Start = Banks.Window, End = Banks.WindowEnd, CodeLength = 2, Commands = Steps.Select(s => s.Shown).ToList(), Values = Values };
            Shown.Prepare();
        }
    }
}
