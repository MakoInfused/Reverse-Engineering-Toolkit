using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>
    /// Scripts which are lists of code, see <see cref="StepFormat"/>. In the original ones only values can be changed, right where they are in the program.
    /// A script can be converted when the routine for that is installed. Then it has a list of its own in the bank of the routine,
    /// and its steps can be added, removed and changed freely. Steps with other values than those of the game get a copy of the code.
    /// </summary>
    public sealed class StepLibrary : IScriptLibrary
    {
        // Behind the code of the routine and in front of its table: where the hook is, and what was there.
        private const int InfoLength = 4, TableEntry = 4, StepEntry = 5;

        /// <summary>Where a command came from.</summary>
        private sealed class Place
        {
            public StepCommandFormat Step;

            /// <summary>The address in the bank of the game, or in the bank of the routine for a copy.</summary>
            public int Address;
            public bool IsCopy;

            /// <summary>For steps which are not known: where they are in their original list, from 1.</summary>
            public int Number;
        }

        private sealed class Script
        {
            public int Pointer;
            public bool IsConverted, HasList;
            public List<ScriptLine> Lines;
        }

        private readonly RomDocument _rom;
        private readonly Dictionary<int, ScriptCommandFormat> _unknown = new Dictionary<int, ScriptCommandFormat>();
        private readonly StepFormat _format;
        private byte[] _program, _bank;
        private int _bankOffset = -1;
        private List<Script> _scripts;
        private ScriptProgram _shown;

        public StepLibrary(RomDocument rom, StepFormat format)
        {
            _rom = rom;
            _format = format;
        }

        public ScriptFormat Format => _format.Shown;

        /// <summary>Finds the bank of the routine, as a headerless offset, or -1 when it is not installed.</summary>
        public Func<int> FindRoutine { get; set; } = () => -1;

        /// <summary>
        /// Called at the end of every change, as a part of it. Gets what the steps of all converted scripts need, see <see cref="StepCommandFormat.Needs"/>.
        /// An <see cref="InvalidOperationException"/> cancels the change.
        /// </summary>
        public Action<IChangeSource, IReadOnlyCollection<string>> Prepare { get; set; }

        /// <summary>Gives a copy of the bank with the code of the game its original bytes back where the program was changed on purpose, so that the steps are still known. Without the header.</summary>
        public Func<byte[], byte[]> Undo { get; set; } = program => program;
        private byte[] _known;

        /// <summary>Names an entry for messages.</summary>
        public Func<int, string> NameScript { get; set; } = index => index.ToString();

        public bool IsInstalled => _format.Routine != null && RoutineBank() >= 0;
        private int CodeBank => _rom.HeaderSize + _format.Banks.ToOffset(_format.Bank);
        private int At(int address) => address - _format.Banks.Window;

        private int RoutineBank()
        {
            int offset = _format.Routine == null || !_rom.IsOpen ? -1 : FindRoutine();
            return offset >= 0 && _rom.CanRead(_rom.HeaderSize + offset, _format.Banks.Size) && HasRoutine(_rom.Read(_rom.HeaderSize + offset, _format.Banks.Size)) ? offset : -1;
        }

        private bool HasRoutine(byte[] bank)
        {
            var code = _format.Routine.CodeBytes;
            return !code.Where((b, i) => !_format.Routine.BankOffsets.Contains(i) && bank[i] != b).Any();
        }

        #region Reading

        public ScriptProgram Program
        {
            get
            {
                if (!_rom.IsOpen || !_rom.CanRead(CodeBank, _format.Banks.Size)) return null;
                var program = _rom.Read(CodeBank, _format.Banks.Size);
                int offset = RoutineBank();
                var bank = offset < 0 ? null : _rom.Read(_rom.HeaderSize + offset, _format.Banks.Size);
                if (_shown != null && offset == _bankOffset && RomDocument.BytesEqual(program, _program) && (bank == null || RomDocument.BytesEqual(bank, _bank))) return _shown;
                _program = program;
                _known = Undo(program);
                _bank = bank;
                _bankOffset = offset;
                Read();
                return _shown;
            }
        }

        private static int Word(byte[] data, int at) => at < 0 || at + 2 > data.Length ? 0 : data[at] | data[at + 1] << 8;
        private static void SetWord(byte[] data, int at, int value)
        {
            data[at] = (byte)value;
            data[at + 1] = (byte)(value >> 8);
        }

        private void Read()
        {
            var original = new Dictionary<int, Script>();
            _scripts = new List<Script>();
            for (int i = 0; i < _format.Count; i++)
            {
                int pointer = Word(_program, At(_format.Table) + i * 2), list = _bank == null ? 0 : Word(_bank, At(_format.Routine.Table) + i * TableEntry);
                if (list != 0 && pointer == HookAddress)
                {
                    _scripts.Add(ReadConverted(list, Word(_bank, At(_format.Routine.Table) + i * TableEntry + 2)));
                    continue;
                }
                if (!original.TryGetValue(pointer, out var script)) original.Add(pointer, script = ReadOriginal(pointer));
                _scripts.Add(script);
            }
            // Whatever is always the last step has to end the script.
            foreach (var command in _unknown.Values) command.Ends = _scripts.Any(s => s.Lines.Last().Command == command);
            var table = new ScriptTableFormat { Name = _format.TableName, Count = _format.Count };
            _shown = ScriptProgram.Create(Format, _scripts.Select((s, i) => new KeyValuePair<ScriptEntry, List<ScriptLine>>(new ScriptEntry { Table = table, Index = i }, s.Lines)).ToList());
            Number(_shown);
        }

        // The control finds commands by their address, so every one gets another number.
        private static void Number(ScriptProgram program)
        {
            int at = 0;
            foreach (var line in program.Lines) line.Address = at++;
        }

        private Script ReadOriginal(int pointer)
        {
            var script = new Script { Pointer = pointer };
            var steps = new List<int>();
            int head = At(pointer), at = head + _format.HeadLength, end = int.MaxValue;
            if (head >= 0 && at < _program.Length && StepFormat.Checksum(_program, head, _format.HeadLength, new KeyValuePair<int, int>[0]) == _format.HeadCheck)
                // The list ends where the first of its own steps starts.
                for (; at < end && steps.Count < 64; at += 2)
                {
                    int step = Word(_program, at);
                    if (step < _format.Banks.Window) break;
                    steps.Add(step);
                    if (At(step) > head) end = Math.Min(end, At(step));
                }
            script.HasList = steps.Count > 0 && at == end;
            if (!script.HasList) steps = new List<int> { pointer };
            script.Lines = CreateLines(steps.Select(a => new Place { Step = FindStep(a), Address = a }).ToList());
            return script;
        }

        private StepCommandFormat FindStep(int address)
        {
            var step = _format.Steps.FirstOrDefault(s => s.Offsets.Contains(address));
            if (step == null || At(address) + step.Length > _program.Length) return null;
            return StepFormat.Checksum(_known, At(address), step.Length, step.Arguments.Select(a => new KeyValuePair<int, int>(a.Offset.Value, a.Length))) == step.Check ? step : null;
        }

        private Script ReadConverted(int list, int pointer)
        {
            var places = new List<Place>();
            int count = _bank[At(list)];
            for (int i = 0; i < count; i++)
            {
                int at = At(list) + 1 + i * StepEntry, address = Word(_bank, at), id = Word(_bank, at + 3);
                bool isCopy = _bank[at + 2] != (byte)_format.Bank;
                places.Add(new Place { Step = isCopy ? _format.Steps.FirstOrDefault(s => s.Id == id) : FindStep(address), Address = address, IsCopy = isCopy, Number = id });
            }
            return new Script { Pointer = pointer, IsConverted = true, HasList = true, Lines = CreateLines(places) };
        }

        private List<ScriptLine> CreateLines(List<Place> places)
        {
            var lines = new List<ScriptLine>();
            for (int i = 0; i < places.Count; i++)
            {
                if (places[i].Step == null && places[i].Number == 0) places[i].Number = i + 1;
                var line = ScriptLine.Create(Format, places[i].Step?.Shown ?? FindUnknown(places[i].Address), null);
                line.Tag = places[i];
                lines.Add(line);
            }
            foreach (var line in lines)
            {
                var place = (Place)line.Tag;
                if (place.Step == null) continue;
                foreach (var argument in place.Step.Arguments)
                {
                    long value = ReadValue(place, argument);
                    if (!argument.IsJump) line.Set(argument.Shown, value);
                    else if (value < lines.Count) line.SetTarget(argument.Shown, lines[(int)value]);
                }
            }
            return lines;
        }

        private long ReadValue(Place place, StepArgumentFormat argument)
        {
            var data = place.IsCopy ? _bank : _program;
            int at = At(place.Address) + (place.IsCopy && place.Step.CodeBytes != null ? argument.CodeOffset : argument.Offset).Value;
            return HexConvert.ReadNumber(data.Skip(at).Take(argument.Length).ToArray(), Endian.Little) >> argument.Shown.FirstBit & argument.Shown.LargestNumber;
        }

        private ScriptCommandFormat FindUnknown(int address)
        {
            if (_unknown.TryGetValue(address, out var command)) return command;
            command = new ScriptCommandFormat { Code = address, Name = "Original code", IsUnknown = true, Description = "A part of the game which has no values that could be changed." };
            _unknown.Add(address, command);
            return command;
        }

        #endregion

        #region Texts

        private Script FindScript(ScriptHome home) => _scripts == null || home.Entries.Count == 0 ? null : _scripts[home.Entries[0].Index];

        public bool IsConverted(int index) => Program != null && index >= 0 && index < _scripts.Count && _scripts[index].IsConverted;

        /// <summary>False for scripts which are a single piece of code. They can be converted as well, but may do something else then.</summary>
        public bool HasCommands(int index) => Program != null && index >= 0 && index < _scripts.Count && _scripts[index].HasList;
        public IEnumerable<int> Converted => Program == null ? new int[0] : Enumerable.Range(0, _scripts.Count).Where(i => _scripts[i].IsConverted);

        public bool HasBytes => false;
        public bool CanName => false;
        public bool CanChange(ScriptHome home) => FindScript(home)?.IsConverted == true;

        private int ShownBank(Place place) => place.IsCopy ? _format.Banks.ToBank(_bankOffset) : _format.Bank;
        public string DescribeShort(ScriptLine line) => line.Tag is Place place ? $"{ShownBank(place):X2}:{place.Address:X4}" : "";

        public Tuple<string, string> DescribeLine(ScriptLine line)
        {
            if (!(line.Tag is Place place)) return Tuple.Create("", (string)null);
            if (place.IsCopy) return Tuple.Create(DescribeShort(line), place.Step?.Offsets.Count == 0 ? "Added by the editor, only for this script" : "A copy with its own values, only for this script");
            var users = FindUsers(place.Address);
            return Tuple.Create(DescribeShort(line), users.Count < 2 || line.Command.Arguments.Count == 0 ? "Code of the game"
                : IsConvertedLine(line) ? "Code of the game. It gets a copy when a value is changed." : $"Code of the game. {users.Count} scripts use it, so a change applies to all of them: {string.Join(", ", users.Select(NameScript))}");
        }

        private bool IsConvertedLine(ScriptLine line) => line.Home != null && CanChange(line.Home);

        /// <summary>The scripts which run a step of the game at this address.</summary>
        private List<int> FindUsers(int address) => Enumerable.Range(0, _scripts.Count).Where(i => _scripts[i].Lines.Any(l => l.Tag is Place p && !p.IsCopy && p.Address == address)).ToList();

        /// <summary>The scripts which change together with this one, because the command is the same code. Empty when it is only one.</summary>
        public IReadOnlyList<string> FindSharers(ScriptLine line)
        {
            var users = line.Tag is Place place && !place.IsCopy && !IsConvertedLine(line) ? FindUsers(place.Address) : new List<int>();
            return users.Count > 1 ? users.Select(NameScript).ToList() : new List<string>();
        }

        public string DescribePlace(ScriptHome home)
        {
            var script = FindScript(home);
            return script == null ? "" : script.IsConverted ? $"Commands in the expanded storage, {_format.Banks.ToBank(_bankOffset):X2}:{Word(_bank, At(_format.Routine.Table) + home.Entries[0].Index * TableEntry):X4}"
                : $"Original game code, {_format.Bank:X2}:{script.Pointer:X4}";
        }

        public string DescribeSpace(ScriptHome home) => home.Entries.Count == 0 ? "" : $"{FindScript(home)?.Lines.Count} command(s)";

        #endregion

        #region Editing

        public void Edit(IChangeSource source, Action<ScriptProgram> edit)
        {
            var program = Program ?? throw new InvalidOperationException("There is no ROM.");
            var before = program.Lines.Where(l => !IsConvertedLine(l)).ToDictionary(l => l, l => l.Clone());
            _shown = null;
            edit(program);
            program.Check();
            var lists = Split(program);
            var code = (byte[])_program.Clone();
            for (int i = 0; i < _scripts.Count; i++)
            {
                if (_scripts[i].IsConverted) continue;
                if (!lists[i].SequenceEqual(_scripts[i].Lines)) throw new InvalidOperationException("Commands can only be added, removed or moved after converting this script.");
                foreach (var line in lists[i]) WriteInPlace(code, line, before[line]);
            }
            _rom.Group(source, rom =>
            {
                WriteChanges(source, rom, CodeBank, code);
                if (_bank == null) return;
                var converted = lists.Select((l, i) => _scripts[i].IsConverted ? l : null).ToList();
                WriteChanges(source, rom, rom.HeaderSize + _bankOffset, Assemble(converted, _scripts.Select(s => s.Pointer).ToList()));
                PrepareFor(source, converted);
            });
            Number(program);
        }

        private void PrepareFor(IChangeSource source, IEnumerable<List<ScriptLine>> converted) =>
            Prepare?.Invoke(source, new HashSet<string>(converted.Where(l => l != null).SelectMany(l => l).Select(l => StepOf(l)?.Needs).Where(n => n != null)));

        private static List<List<ScriptLine>> Split(ScriptProgram program)
        {
            var lists = new List<List<ScriptLine>>();
            foreach (var entry in program.Entries)
            {
                var home = entry.Start.Home;
                lists.Add(program.Lines.Where(l => l.Home == home).ToList());
            }
            return lists;
        }

        private void WriteInPlace(byte[] code, ScriptLine line, ScriptLine before)
        {
            if (!(line.Tag is Place place) || place.Step == null) return;
            foreach (var argument in place.Step.Arguments)
            {
                if (argument.IsJump)
                {
                    if (line.GetTarget(argument.Shown) != before.GetTarget(argument.Shown)) throw new InvalidOperationException("Where a command goes can only be changed after converting this script.");
                }
                else if (line.Get(argument.Shown) != before.Get(argument.Shown)) WriteValue(code, At(place.Address) + argument.Offset.Value, argument, line.Get(argument.Shown));
            }
        }

        private static void WriteValue(byte[] data, int at, StepArgumentFormat argument, long value)
        {
            long raw = HexConvert.ReadNumber(data.Skip(at).Take(argument.Length).ToArray(), Endian.Little), mask = argument.Shown.LargestNumber << argument.Shown.FirstBit;
            HexConvert.WriteNumber(raw & ~mask | value << argument.Shown.FirstBit, argument.Length, Endian.Little).CopyTo(data, at);
        }

        private static void WriteChanges(IChangeSource source, RomDocument rom, int offset, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (rom.Data[offset + i] == bytes[i]) continue;
                int start = i;
                while (i < bytes.Length && rom.Data[offset + i] != bytes[i]) i++;
                rom.Write(source, offset + start, bytes.Skip(start).Take(i - start).ToArray());
            }
        }

        /// <summary>The bank of the routine with these lists. Null for scripts which are not converted.</summary>
        private byte[] Assemble(List<List<ScriptLine>> lists, List<int> pointers)
        {
            var routine = _format.Routine;
            var bank = new byte[_format.Banks.Size];
            int start = At(routine.Table) + _format.Count * TableEntry, at = start;
            Array.Copy(_bank, bank, start);
            var copies = new Dictionary<string, int>();
            void Need(int bytes)
            {
                if (at + bytes > bank.Length) throw new ScriptSpaceException(at + bytes - bank.Length);
            }
            for (int i = 0; i < lists.Count; i++)
            {
                int entry = At(routine.Table) + i * TableEntry;
                SetWord(bank, entry, 0);
                SetWord(bank, entry + 2, 0);
                var lines = lists[i];
                if (lines == null) continue;
                if (lines.Count > 0xFF) throw new InvalidOperationException("A script can have 255 commands at most.");
                Need(1 + lines.Count * StepEntry);
                int list = at;
                SetWord(bank, entry, list + _format.Banks.Window);
                SetWord(bank, entry + 2, pointers[i]);
                bank[list] = (byte)lines.Count;
                at += 1 + lines.Count * StepEntry;
                for (int n = 0; n < lines.Count; n++)
                {
                    int target = list + 1 + n * StepEntry;
                    var found = FindOriginal(lines, n);
                    if (found != null)
                    {
                        SetWord(bank, target, found.Address);
                        bank[target + 2] = (byte)_format.Bank;
                        SetWord(bank, target + 3, found.Step?.Id ?? found.Number);
                        continue;
                    }
                    var copy = CreateCopy(lines, n, out var step);
                    string key = HexConvert.ToHexString(copy);
                    if (!copies.TryGetValue(key, out int address))
                    {
                        Need(copy.Length);
                        copy.CopyTo(bank, at);
                        copies.Add(key, address = at);
                        at += copy.Length;
                    }
                    SetWord(bank, target, address + _format.Banks.Window);
                    bank[target + 2] = (byte)_format.Banks.ToBank(_bankOffset);
                    SetWord(bank, target + 3, step.Id);
                }
            }
            return bank;
        }

        private StepCommandFormat StepOf(ScriptLine line) => _format.Steps.FirstOrDefault(s => s.Shown == line.Command);

        private static long ValueOf(List<ScriptLine> lines, ScriptLine line, StepArgumentFormat argument)
        {
            if (!argument.IsJump) return line.Get(argument.Shown);
            int place = lines.IndexOf(line.GetTarget(argument.Shown));
            return place >= 0 ? place : throw new InvalidOperationException($"“{line.Command.Name}” does not say where to go.");
        }

        /// <summary>The step of the game which already is what is wanted, or null.</summary>
        private Place FindOriginal(List<ScriptLine> lines, int number)
        {
            var line = lines[number];
            var step = StepOf(line);
            if (step == null)
            {
                var place = line.Tag as Place ?? throw new InvalidOperationException("This command does not exist here.");
                if (place.Number != number + 1) throw new InvalidOperationException($"“{line.Command.Name}” ({DescribeShort(line)}) only works as command {place.Number}, because its code may count the commands. "
                    + "Add or remove commands behind it instead.");
                return place;
            }
            if (step.Place != null && step.Place != number + 1) throw new InvalidOperationException($"“{step.Name}” only works as command {step.Place}, because its code counts the commands. Add or remove commands behind it instead.");
            foreach (int address in step.Offsets.Where(a => FindStep(a) == step))
            {
                var place = new Place { Step = step, Address = address };
                if (step.Arguments.All(a => ReadValue(place, a) == ValueOf(lines, line, a))) return place;
            }
            return null;
        }

        private byte[] CreateCopy(List<ScriptLine> lines, int number, out StepCommandFormat step)
        {
            var line = lines[number];
            step = StepOf(line);
            byte[] copy;
            if (step.CodeBytes != null) copy = (byte[])step.CodeBytes.Clone();
            else
            {
                var wanted = step;
                int address = step.Offsets.Where(a => FindStep(a) == wanted).DefaultIfEmpty(-1).First();
                if (!step.CanCopy || address < 0) throw new InvalidOperationException($"“{step.Name}” cannot have other values or go somewhere else, because its code only works in its original place.");
                copy = _program.Skip(At(address)).Take(step.Length).ToArray();
            }
            foreach (var argument in step.Arguments) WriteValue(copy, (step.CodeBytes != null ? argument.CodeOffset : argument.Offset).Value, argument, ValueOf(lines, line, argument));
            return copy;
        }

        #endregion

        #region Converting

        private int HookAddress => _bank == null ? -1 : Word(_bank, At(_format.Routine.Table) - InfoLength);

        /// <summary>Puts the routine into an empty bank.</summary>
        /// <param name="bank">The headerless offset of the bank.</param>
        /// <param name="hook">The headerless offset of <see cref="HookLength"/> free bytes in the bank of the scripts.</param>
        public void Install(IChangeSource source, int bank, int hook)
        {
            var routine = _format.Routine;
            var bytes = new byte[_format.Banks.Size];
            byte number = (byte)_format.Banks.ToBank(bank);
            routine.CodeBytes.CopyTo(bytes, 0);
            foreach (int at in routine.BankOffsets) bytes[at] = number;
            var jump = (byte[])routine.HookBytes.Clone();
            jump[routine.HookBankAt] = number;
            int info = At(routine.Table) - InfoLength;
            SetWord(bytes, info, hook - _format.Banks.ToOffset(_format.Bank) + _format.Banks.Window);
            bytes[info + 2] = _rom.Data[_rom.HeaderSize + hook];
            _rom.Group(source, rom =>
            {
                WriteChanges(source, rom, rom.HeaderSize + bank, bytes);
                rom.Write(source, rom.HeaderSize + hook, jump);
            });
        }

        public int HookLength => _format.Routine.HookBytes.Length;

        /// <summary>Lets all scripts use the code of the game again. The bank of the routine is empty afterwards.</summary>
        public void Uninstall(IChangeSource source)
        {
            if (Program == null || _bank == null) return;
            int hook = HookAddress, bank = _bankOffset;
            byte fill = _bank[At(_format.Routine.Table) - InfoLength + 2];
            var scripts = _scripts;
            _rom.Group(source, rom =>
            {
                for (int i = 0; i < scripts.Count; i++)
                    if (scripts[i].IsConverted) WritePointer(source, i, scripts[i].Pointer);
                rom.Write(source, CodeBank + At(hook), Enumerable.Repeat(fill, HookLength).ToArray());
                rom.Write(source, rom.HeaderSize + bank, new byte[_format.Banks.Size]);
                PrepareFor(source, new List<ScriptLine>[0]);
            });
        }

        private void WritePointer(IChangeSource source, int index, int pointer) =>
            _rom.Write(source, CodeBank + At(_format.Table) + index * 2, HexConvert.WriteNumber(pointer, 2, Endian.Little));

        /// <summary>The commands of a script which has just been converted.</summary>
        private List<ScriptLine> FirstCommands(Script script)
        {
            var parts = script.HasList ? null : StepOf(script.Lines[0])?.Parts;
            return parts == null || parts.Count == 0 ? script.Lines : parts.Select(p => ScriptLine.Create(Format, p.Shown, null)).ToList();
        }

        /// <summary>
        /// Gives a script its own list of commands, which does the same as before. A script which is a single piece of code becomes the commands which
        /// the format names for it, or a list with this one command.
        /// </summary>
        public void Convert(IChangeSource source, int index) => Switch(source, index, true);

        /// <summary>Lets a script use the code of the game again. Its commands are lost.</summary>
        public void Restore(IChangeSource source, int index) => Switch(source, index, false);

        private void Switch(IChangeSource source, int index, bool convert)
        {
            if (Program == null || _bank == null) throw new InvalidOperationException("The routine for converted scripts is not installed.");
            if (_scripts[index].IsConverted == convert) return;
            var lists = _scripts.Select((s, i) => i == index ? convert ? FirstCommands(s) : null : s.IsConverted ? s.Lines : null).ToList();
            var bytes = Assemble(lists, _scripts.Select(s => s.Pointer).ToList());
            int pointer = convert ? HookAddress : _scripts[index].Pointer, offset = _bankOffset;
            _rom.Group(source, rom =>
            {
                WriteChanges(source, rom, rom.HeaderSize + offset, bytes);
                WritePointer(source, index, pointer);
                PrepareFor(source, lists);
            });
        }

        #endregion
    }
}
