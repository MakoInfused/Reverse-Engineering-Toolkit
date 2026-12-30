using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HexTools.Core
{
    /// <summary>Thrown when longer scripts have no place to go.</summary>
    public sealed class ScriptSpaceException : InvalidOperationException
    {
        public ScriptSpaceException(int missing) : base($"The scripts need {missing:N0} more byte(s) than there is space for.") => Missing = missing;
        public int Missing { get; }
    }

    /// <summary>
    /// The scripts of the open ROM. Reads them again whenever something changed, and writes every edit as one undo step.
    /// When they get too long for their place, all of them move to another bank together.
    /// </summary>
    public sealed class ScriptLibrary : IScriptLibrary
    {
        private readonly RomDocument _rom;
        private byte[] _bank;
        private int _bankOffset;
        private ScriptProgram _program;

        public ScriptLibrary(RomDocument rom, ScriptFormat format)
        {
            _rom = rom;
            Format = format;
        }

        public ScriptFormat Format { get; }

        /// <summary>
        /// Finds an empty bank, given the headerless offset of the current one, and returns its headerless offset, or -1.
        /// Whatever it writes to the ROM belongs to the same undo step. Without it, the scripts always stay in their place.
        /// </summary>
        public Func<IChangeSource, int, int> FindBank { get; set; }

        /// <summary>
        /// Called at the end of every change, as a part of it. Gets what the commands of all scripts need, see <see cref="ScriptCommandFormat.Needs"/>.
        /// An <see cref="InvalidOperationException"/> cancels the change.
        /// </summary>
        public Action<IChangeSource, IReadOnlyCollection<string>> Prepare { get; set; }

        /// <summary>The number of the bank which has the scripts now.</summary>
        public int Bank { get; private set; }
        public bool IsMoved { get; private set; }

        /// <summary>The bytes which the scripts use, and those which are left for them in this bank.</summary>
        public int UsedSpace { get; private set; }
        public int FreeSpace { get; private set; }

        /// <summary>The scripts as they are in the ROM now. Null when there is no ROM, or when it has no such bank.</summary>
        public ScriptProgram Program
        {
            get
            {
                if (!_rom.IsOpen) return null;
                int bank = Format.BankOffsets.Count > 0 && _rom.CanRead(_rom.HeaderSize + Format.BankOffsets[0], 1) ? _rom.Data[_rom.HeaderSize + Format.BankOffsets[0]] : Format.Bank;
                int offset = Format.Banks.ToOffset(bank);
                if (!_rom.CanRead(_rom.HeaderSize + offset, Format.Banks.Size))
                {
                    bank = Format.Bank;
                    offset = Format.Banks.ToOffset(bank);
                    if (!_rom.CanRead(_rom.HeaderSize + offset, Format.Banks.Size)) return null;
                }
                var bytes = _rom.Read(_rom.HeaderSize + offset, Format.Banks.Size);
                var pointers = Format.Pointers.SelectMany(p => _rom.Read(_rom.HeaderSize + p.Offset, Format.PointerLength)).ToArray();
                if (_program != null && offset == _bankOffset && RomDocument.BytesEqual(_bank, bytes) && RomDocument.BytesEqual(_pointers, pointers)) return _program;

                _bank = bytes;
                _pointers = pointers;
                _bankOffset = offset;
                Bank = bank;
                IsMoved = offset != Format.Banks.ToOffset(Format.Bank);
                _program = ScriptProgram.Read(Format, bytes, _rom.Data, _rom.HeaderSize);
                var last = _program.Lines.LastOrDefault();
                int used = last == null ? Format.Start : last.Address + last.Length;
                UsedSpace = used - Format.Start;
                _end = IsMoved ? FindEnd(bytes, used) : Format.End;
                int names = IsMoved ? ReadNames(bytes, _program) : 0;
                FreeSpace = Math.Max(0, _end - used);
                // The names are at the end of the bank, so the space for both is one.
                if (names > 0 && _end == bytes.Length + Format.Banks.Window - names) _end += names;
                _end -= Format.Banks.Window;
                return _program;
            }
        }
        private byte[] _pointers;

        /// <summary>The first byte in the bank which is not for the scripts and names.</summary>
        private int _end;

        #region Names

        // At the end of the bank: for every name an address, the length and the text, and behind all of them their length in total and a mark.
        private static readonly byte[] NameMark = { 0x4E, 0x4D };
        private const int NameFoot = 4;

        /// <returns>The bytes which the names use.</returns>
        private int ReadNames(byte[] bank, ScriptProgram program)
        {
            int foot = bank.Length - NameFoot;
            if (bank[foot + 2] != NameMark[0] || bank[foot + 3] != NameMark[1]) return 0;
            int length = bank[foot] | bank[foot + 1] << 8, at = foot - length;
            if (at < 0) return 0;
            while (at + 3 <= foot)
            {
                int address = bank[at] | bank[at + 1] << 8, count = bank[at + 2];
                if (at + 3 + count > foot) break;
                if (program.At(address) is ScriptLine line) line.Name = Encoding.UTF8.GetString(bank, at + 3, count);
                at += 3 + count;
            }
            return length + NameFoot;
        }

        private static byte[] WriteNames(ScriptProgram program)
        {
            var bytes = new List<byte>();
            foreach (var line in program.Lines.Where(l => !string.IsNullOrEmpty(l.Name)))
            {
                var text = Encoding.UTF8.GetBytes(line.Name);
                if (text.Length > 0xFF) throw new InvalidOperationException("The name is too long.");
                bytes.Add((byte)line.Address);
                bytes.Add((byte)(line.Address >> 8));
                bytes.Add((byte)text.Length);
                bytes.AddRange(text);
            }
            if (bytes.Count == 0) return new byte[0];
            int length = bytes.Count;
            bytes.Add((byte)length);
            bytes.Add((byte)(length >> 8));
            bytes.AddRange(NameMark);
            return bytes.ToArray();
        }

        #endregion

        // In another bank, everything which is empty behind the scripts is for them.
        private int FindEnd(byte[] bank, int used)
        {
            int at = used - Format.Banks.Window;
            while (at < bank.Length && bank[at] == 0) at++;
            return Format.Banks.Window + at;
        }

        #region Texts

        public bool HasBytes => true;
        public bool CanName => _program?.IsComplete == true && (IsMoved ? _end == Format.Banks.Size : FindBank != null);
        public IReadOnlyList<string> FindSharers(ScriptLine line) => new string[0];
        public bool CanChange(ScriptHome home) => _program?.IsComplete == true;
        public string DescribeShort(ScriptLine line) => HexConvert.ToHexString(line.Bytes, " ");
        public Tuple<string, string> DescribeLine(ScriptLine line) => Tuple.Create(DescribeShort(line), $"{line.Length} byte(s) at {Bank:X2}:{line.Address:X4}");
        public string DescribePlace(ScriptHome home) => $"{(IsMoved ? "Expanded storage" : "Original place")}, {Bank:X2}:{home.Start.Address:X4}";
        public string DescribeSpace(ScriptHome home) => FreeSpace > 0 || IsMoved || FindBank == null
            ? $"Space left for all scripts: {FreeSpace:N0} bytes" : "Space left for all scripts: 0 bytes (they move when needed)";

        #endregion

        /// <summary>Changes the scripts. When something is wrong with the result, the ROM stays as it is.</summary>
        /// <param name="edit">Gets the current <see cref="Program"/>. Its lines have their new addresses afterwards.</param>
        /// <exception cref="ScriptSpaceException">There is no space for the scripts.</exception>
        /// <exception cref="InvalidOperationException">The change is not possible. The message says why.</exception>
        public void Edit(IChangeSource source, Action<ScriptProgram> edit)
        {
            var program = Program ?? throw new InvalidOperationException("There is no ROM.");
            // Whatever happens, these lines are not the ones in the ROM anymore.
            _program = null;
            if (!program.IsComplete)
            {
                EditInPlace(source, program, edit);
                return;
            }
            edit(program);
            var bytes = program.Assemble();
            var names = WriteNames(program);
            int first = Format.Start - Format.Banks.Window, offset = _bankOffset;
            if (IsMoved && names.Length > 0 && _end != _bank.Length) throw new InvalidOperationException("There is other data behind the scripts, so there is no place for names.");
            int capacity = _end - first - names.Length;
            _rom.Group(source, rom =>
            {
                var bank = (byte[])_bank.Clone();
                if (bytes.Length > capacity || names.Length > 0 && !IsMoved)
                {
                    int target = !IsMoved && Format.BankOffsets.Count > 0 && FindBank != null ? FindBank(source, _bankOffset) : -1;
                    if (target < 0) throw new ScriptSpaceException(Math.Max(bytes.Length + names.Length - (_end - first), 1));
                    var moved = new byte[bank.Length];
                    int start = Format.CopyStart - Format.Banks.Window;
                    Array.Copy(bank, start, moved, start, Format.End - Format.CopyStart);
                    if (first + bytes.Length + names.Length > bank.Length) throw new ScriptSpaceException(first + bytes.Length + names.Length - bank.Length);
                    bank = moved;
                    offset = target;
                    foreach (int at in Format.BankOffsets) rom.Write(source, rom.HeaderSize + at, new[] { (byte)Format.Banks.ToBank(target) });
                }
                Array.Clear(bank, first, offset == _bankOffset ? _end - first : bank.Length - first);
                bytes.CopyTo(bank, first);
                names.CopyTo(bank, bank.Length - names.Length);
                foreach (var entry in program.Entries)
                {
                    if (entry.Start == null) continue;
                    var pointer = HexConvert.WriteNumber(entry.Start.Address, Format.PointerLength, Format.Endian);
                    if (entry.Table != null) pointer.CopyTo(bank, entry.Table.Address - Format.Banks.Window + entry.Index * Format.PointerLength);
                    else rom.Write(source, rom.HeaderSize + Format.Pointers[entry.Index].Offset, pointer);
                }
                WriteChanges(source, rom, rom.HeaderSize + offset, bank);
                Prepare?.Invoke(source, new HashSet<string>(program.Lines.Select(l => l.Command?.Needs).Where(n => n != null)));
            });
        }

        // Without knowing everything, nothing can get another address.
        private void EditInPlace(IChangeSource source, ScriptProgram program, Action<ScriptProgram> edit)
        {
            var before = program.Lines.ToList();
            var starts = program.Entries.Select(e => e.Start).ToList();
            var lengths = before.Select(l => l.Length).ToList();
            edit(program);
            if (!before.SequenceEqual(program.Lines) || !starts.SequenceEqual(program.Entries.Select(e => e.Start)) || !lengths.SequenceEqual(program.Lines.Select(l => l.Length)))
                throw new InvalidOperationException("Some scripts of this ROM could not be read, probably because of a patch. So only values can be changed, and no commands can be added, removed or replaced by longer ones.\n\n"
                    + string.Join("\n", program.Problems.Take(3)));
            var bank = (byte[])_bank.Clone();
            foreach (var line in program.Lines.Where(l => l.Command != null))
            {
                foreach (var target in line.Targets)
                    line.Write(target.Key, line.FindValue(target.Key, target.Value) ?? throw new InvalidOperationException($"“{line.Command.Name}” cannot jump that far."));
                line.Bytes.CopyTo(bank, line.Address - Format.Banks.Window);
            }
            WriteChanges(source, _rom, _rom.HeaderSize + _bankOffset, bank);
        }

        private static void WriteChanges(IChangeSource source, RomDocument rom, int offset, byte[] bytes)
        {
            int first = 0, last = bytes.Length - 1;
            while (first <= last && rom.Data[offset + first] == bytes[first]) first++;
            while (last > first && rom.Data[offset + last] == bytes[last]) last--;
            if (first <= last) rom.Write(source, offset + first, bytes.Skip(first).Take(last - first + 1).ToArray());
        }
    }
}
