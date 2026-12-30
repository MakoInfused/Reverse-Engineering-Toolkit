using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>
    /// All scripts of a bank as commands. Scripts often go on inside of others, so they can only be understood together.
    /// Everything is found by following the pointers and the jumps.
    /// </summary>
    public sealed class ScriptProgram
    {
        private readonly List<ScriptLine> _lines;
        private readonly HashSet<Tuple<ScriptHome, ScriptHome>> _passages = new HashSet<Tuple<ScriptHome, ScriptHome>>();
        private List<ScriptHome> _homes = new List<ScriptHome>();
        private Dictionary<ScriptLine, List<ScriptHome>> _users;

        private ScriptProgram(ScriptFormat format, List<ScriptLine> lines)
        {
            Format = format;
            _lines = lines;
        }

        public ScriptFormat Format { get; }

        /// <summary>In the order of their addresses.</summary>
        public IReadOnlyList<ScriptLine> Lines => _lines;
        public List<ScriptEntry> Entries { get; } = new List<ScriptEntry>();
        public IReadOnlyList<ScriptHome> Homes => _homes;

        /// <summary>What could not be read. Commands can only be added or removed when there is nothing.</summary>
        public List<string> Problems { get; } = new List<string>();
        public bool IsComplete => Problems.Count == 0;

        #region Reading

        /// <param name="bank">The bytes of the bank, so that 0 is the first address of its window.</param>
        /// <param name="data">The whole ROM with its header, for the pointers in the program.</param>
        public static ScriptProgram Read(ScriptFormat format, byte[] bank, byte[] data, int headerSize)
        {
            int window = format.Banks.Window;
            var program = new ScriptProgram(format, new List<ScriptLine>());
            foreach (var table in format.Tables)
                for (int i = 0; i < table.Count; i++)
                    program.Entries.Add(new ScriptEntry { Table = table, Index = i, Address = Number(format, bank, table.Address - window + i * format.PointerLength) });
            for (int i = 0; i < format.Pointers.Count; i++)
                program.Entries.Add(new ScriptEntry { Index = i, Name = format.Pointers[i].Name, Address = Number(format, data, headerSize + format.Pointers[i].Offset) });

            var found = new SortedDictionary<int, ScriptLine>();
            var open = new Stack<int>(program.Entries.Select(e => e.Address).Distinct());
            while (open.Count > 0)
            {
                int at = open.Pop();
                while (!found.ContainsKey(at))
                {
                    var line = at < format.Start ? null : ScriptLine.Read(format, bank, at - window, bank.Length);
                    if (line == null)
                    {
                        program.Problems.Add(at < format.Start || at >= format.Banks.WindowEnd ? $"A script goes to {at:X4}, which is outside of the scripts."
                            : $"There is no known command at {at:X4}.");
                        break;
                    }
                    line.Address = at;
                    found.Add(at, line);
                    foreach (var jump in line.Arguments.Where(a => a.IsJump))
                        if (line.FindTarget(jump) is int target && target >= 0) open.Push(target);
                    if (line.Ends) break;
                    at += line.Length;
                }
            }

            // Commands which nothing leads to can only be recognized when they fill the space between others exactly.
            var known = found.Values.ToList();
            for (int i = 0; i + 1 < known.Count; i++)
            {
                int from = known[i].Address + known[i].Length, to = known[i + 1].Address, at = from;
                if (to <= from) continue;
                var unused = new List<ScriptLine>();
                while (at < to && ScriptLine.Read(format, bank, at - window, to - window) is ScriptLine other)
                {
                    other.Address = at;
                    other.IsUnused = true;
                    unused.Add(other);
                    at += other.Length;
                }
                if (at != to || !unused.SelectMany(l => l.Arguments.Where(a => a.IsJump).Select(l.FindTarget)).All(t => t < 0 || found.ContainsKey(t) || unused.Any(l => l.Address == t))) continue;
                foreach (var other in unused) found.Add(other.Address, other);
            }

            int next = format.Start;
            foreach (var line in found.Values)
            {
                if (line.Address < next) program.Problems.Add($"The commands at {line.Address:X4} are in the middle of another one.");
                else if (line.Address > next) program._lines.Add(new ScriptLine(format, null, bank.Skip(next - window).Take(line.Address - next).ToArray()) { Address = next });
                program._lines.Add(line);
                next = Math.Max(next, line.Address + line.Length);
            }
            foreach (var line in found.Values)
                foreach (var jump in line.Arguments.Where(a => a.IsJump).ToList())
                    if (line.FindTarget(jump) is int target && target >= 0 && found.TryGetValue(target, out var there)) line.SetTarget(jump, there);
            foreach (var entry in program.Entries) entry.Start = found.TryGetValue(entry.Address, out var start) ? start : null;
            program.FindHomes();
            return program;
        }

        /// <summary>For scripts which were read in another way. Every list is a script which ends by itself.</summary>
        /// <param name="scripts">The same list for scripts which are the same one.</param>
        internal static ScriptProgram Create(ScriptFormat format, IReadOnlyList<KeyValuePair<ScriptEntry, List<ScriptLine>>> scripts)
        {
            var lists = scripts.Select(s => s.Value).Distinct().ToList();
            var program = new ScriptProgram(format, lists.SelectMany(l => l).ToList());
            foreach (var script in scripts)
            {
                script.Key.Start = script.Value.FirstOrDefault();
                program.Entries.Add(script.Key);
            }
            var places = program._lines.Select((l, i) => new { l, i }).ToDictionary(p => p.l, p => p.i);
            foreach (var list in lists.Where(l => l.Count > 0))
            {
                var reach = program.FindReach(list[0], places);
                foreach (var line in list) line.IsUnused = !reach.Contains(line);
            }
            program.FindHomes();
            return program;
        }

        private static int Number(ScriptFormat format, byte[] data, int at) =>
            at < 0 || at + format.PointerLength > data.Length ? -1 : (int)HexConvert.ReadNumber(data.Skip(at).Take(format.PointerLength).ToArray(), format.Endian);

        /// <summary>The command at an address, or null.</summary>
        public ScriptLine At(int address) => _lines.FirstOrDefault(l => l.Address == address && l.Command != null);

        #endregion

        #region Sharing

        private HashSet<ScriptLine> FindReach(ScriptLine start, Dictionary<ScriptLine, int> places)
        {
            var reach = new HashSet<ScriptLine>();
            var open = new Stack<ScriptLine>();
            open.Push(start);
            while (open.Count > 0)
            {
                var line = open.Pop();
                while (line != null && line.Command != null && reach.Add(line))
                {
                    foreach (var target in line.Targets) open.Push(target.Value);
                    int place = places[line] + 1;
                    line = line.Ends || place >= _lines.Count ? null : _lines[place];
                }
            }
            return reach;
        }

        private void FindHomes()
        {
            var places = _lines.Select((l, i) => new { l, i }).ToDictionary(p => p.l, p => p.i);
            var starts = Entries.Where(e => e.Start != null).GroupBy(e => e.Start).ToDictionary(g => g.Key, g => g.ToList());
            _homes = new List<ScriptHome>();
            ScriptHome home = null;
            ScriptLine before = null;
            foreach (var line in _lines)
            {
                if (line.Command == null)
                {
                    before = line;
                    continue;
                }
                bool isStart = starts.TryGetValue(line, out var entries);
                if (isStart || home == null || !line.IsUnused && (before == null || before.Ends || before.IsUnused) && !home.Reach.Contains(line))
                {
                    home = new ScriptHome { Start = line, Reach = FindReach(line, places) };
                    if (isStart) home.Entries.AddRange(entries);
                    _homes.Add(home);
                }
                if (before != null && !before.Ends && before.Home != home) _passages.Add(Tuple.Create(before.Home, home));
                line.Home = home;
                before = line;
            }
            _users = null;
            int parts = 0;
            foreach (var part in _homes.Where(h => h.IsPart))
            {
                part.IsPrivate = FindUsers(part.Start).Count == 1;
                if (!part.IsPrivate) part.PartNumber = ++parts;
            }
            // With another number of parts, nobody knows which is which.
            foreach (var part in _homes.Where(h => h.IsPart && !h.IsPrivate)) part.UsualName = parts == Format.PartNames.Count ? Format.PartNames[part.PartNumber - 1] : null;
        }

        /// <summary>Everybody who runs this command, except for parts.</summary>
        public IReadOnlyList<ScriptHome> FindUsers(ScriptLine line)
        {
            if (_users == null)
            {
                _users = new Dictionary<ScriptLine, List<ScriptHome>>();
                foreach (var home in _homes.Where(h => !h.IsPart))
                    foreach (var reached in home.Reach)
                    {
                        if (!_users.TryGetValue(reached, out var list)) _users.Add(reached, list = new List<ScriptHome>());
                        list.Add(home);
                    }
            }
            return _users.TryGetValue(line, out var users) ? users : new List<ScriptHome>();
        }

        /// <summary>What a script runs, in the order in which it gets there.</summary>
        public List<ScriptSection> FindSections(ScriptHome script)
        {
            var sections = new List<ScriptSection>();
            var done = new HashSet<ScriptLine>();
            var places = _lines.Select((l, i) => new { l, i }).ToDictionary(p => p.l, p => p.i);
            var open = new List<ScriptLine> { script.Start };
            while (open.Count > 0)
            {
                var first = open[0];
                open.RemoveAt(0);
                if (done.Contains(first) || !script.Reach.Contains(first)) continue;
                var home = first.Home;
                // Everything of this home which the script uses, from the lowest address on.
                var lines = _lines.Where(l => l.Home == home && (script.Reach.Contains(l) || home == script && l.IsUnused)).ToList();
                var section = new ScriptSection { Home = home, IsOwn = home == script || home.IsPrivate, FirstNumber = places[lines[0]] - places[home.Start] + 1 };
                section.Lines.AddRange(lines);
                sections.Add(section);
                done.UnionWith(lines);
                var last = lines[lines.Count - 1];
                int next = places[last] + 1;
                if (!last.Ends && next < _lines.Count && _lines[next].Command != null && !done.Contains(_lines[next])) open.Insert(0, _lines[next]);
                open.AddRange(lines.SelectMany(l => l.Targets).Select(t => t.Value).Where(t => t.Home != home && !done.Contains(t)));
            }
            return sections;
        }

        #endregion

        #region Editing

        private int Place(ScriptLine line)
        {
            int place = _lines.IndexOf(line);
            return place >= 0 ? place : throw new InvalidOperationException("The command is not in the scripts anymore.");
        }

        public ScriptLine Create(ScriptCommandFormat command, ScriptLine target) => ScriptLine.Create(Format, command, target);

        /// <summary>Adds commands before or behind another one. What jumps to the other one still does.</summary>
        public void Insert(ScriptLine other, bool behind, params ScriptLine[] lines)
        {
            if (lines.Length == 0) return;
            foreach (var line in lines) line.Home = other.Home;
            _lines.InsertRange(Place(other) + (behind ? 1 : 0), lines);
            // A script which starts here starts with the new command.
            if (behind) return;
            foreach (var entry in Entries.Where(e => e.Start == other)) entry.Start = lines[0];
            // The script in front of it did not run the new commands before.
            int first = Place(lines[0]);
            if (first > 0 && _lines[first - 1] is ScriptLine last && !last.Ends && last.Home != other.Home && Format.LongJumpCommand != null)
                _lines.Insert(first, new ScriptLine(Format, Format.LongJumpCommand, CreateJump(other)) { Home = last.Home }.With(Format.LongJumpCommand.Arguments[0], other));
        }

        private byte[] CreateJump(ScriptLine target) => Create(Format.LongJumpCommand, target).Bytes;

        /// <summary>Everything which jumps to one of these lines from somewhere else, or starts there.</summary>
        public int CountLinks(IReadOnlyCollection<ScriptLine> lines) =>
            _lines.Where(l => !lines.Contains(l)).SelectMany(l => l.Targets).Count(t => lines.Contains(t.Value));

        /// <summary>Removes commands. What jumped there goes to the one behind them.</summary>
        public void Remove(IReadOnlyCollection<ScriptLine> lines)
        {
            foreach (var line in lines)
            {
                int place = Place(line);
                var next = _lines.Skip(place + 1).FirstOrDefault(l => !lines.Contains(l) && l.Command != null);
                Redirect(line, next != null && (next.Home == line.Home || !line.Ends) ? next : null);
            }
            foreach (var line in lines) _lines.Remove(line);
        }

        /// <summary>Puts another command in the place of one.</summary>
        public void Replace(ScriptLine old, ScriptLine line)
        {
            line.Home = old.Home;
            _lines[Place(old)] = line;
            Redirect(old, line);
        }

        private void Redirect(ScriptLine from, ScriptLine to)
        {
            // The name belongs to the place, and whatever goes there does so from now on.
            if (to != null && to.Name == null) to.Name = from.Name;
            foreach (var entry in Entries.Where(e => e.Start == from))
                entry.Start = to ?? throw new InvalidOperationException("This is the only command of a script. Replace it instead of deleting it.");
            foreach (var line in _lines)
                foreach (var target in line.Targets.Where(t => t.Value == from).ToList())
                    line.SetTarget(target.Key, to ?? throw new InvalidOperationException("Another command jumps to this one, and there is nothing behind it. Change that jump first."));
        }

        /// <summary>Moves neighbors by one place inside of their script.</summary>
        /// <returns>False when they are at its end already.</returns>
        public bool Move(IReadOnlyList<ScriptLine> lines, int direction)
        {
            int first = lines.Min(Place), last = lines.Max(Place), other = direction < 0 ? first - 1 : last + 1;
            if (last - first + 1 != lines.Count) throw new InvalidOperationException("Only commands which follow each other can be moved together.");
            if (other < 0 || other >= _lines.Count || _lines[other].Home != _lines[first].Home || _lines[other].Command == null) return false;
            var neighbor = _lines[other];
            var starts = Entries.Where(e => e.Start == (direction < 0 ? neighbor : _lines[first])).ToList();
            _lines.RemoveAt(other);
            _lines.Insert(direction < 0 ? last : first, neighbor);
            // A script still starts at its first command.
            foreach (var entry in starts) entry.Start = _lines[Math.Min(first, other)];
            return true;
        }

        /// <summary>Removes what ran before, and is not used by anybody now.</summary>
        private void RemoveAbandoned()
        {
            var places = _lines.Select((l, i) => new { l, i }).ToDictionary(p => p.l, p => p.i);
            var used = new HashSet<ScriptLine>();
            foreach (var start in Entries.Where(e => e.Start != null).Select(e => e.Start).Distinct())
                if (!used.Contains(start)) used.UnionWith(FindReach(start, places));
            _lines.RemoveAll(l => l.Command != null && !used.Contains(l) && (!l.IsUnused || l.Targets.Any(t => !used.Contains(t.Value))));
        }

        /// <summary>Gives a script commands of its own in place of shared ones.</summary>
        /// <param name="entry">The script. Others which start at the same command keep the old one.</param>
        /// <param name="home">What it gets a copy of. Its own home for the whole script.</param>
        /// <returns>The first command of the copy.</returns>
        public ScriptLine MakeOwnCopy(ScriptEntry entry, ScriptHome home)
        {
            var script = entry.Start.Home;
            var reach = script.Reach;
            var copies = new Dictionary<ScriptLine, ScriptLine>();
            bool isWhole = home == script;
            // Commands which lead to the copy have to be the script's own as well.
            bool IsOwn(ScriptLine line) => !isWhole && FindUsers(line).Count == 1 && script.Entries.Count == 1;
            var homes = new HashSet<ScriptHome> { home };
            for (bool more = true; more;)
            {
                more = false;
                for (int i = 0; i < _lines.Count; i++)
                {
                    var line = _lines[i];
                    if (line.Command == null || !reach.Contains(line) || IsOwn(line) || homes.Contains(line.Home)) continue;
                    var next = !line.Ends && i + 1 < _lines.Count ? _lines[i + 1] : null;
                    if (!isWhole && (line.Targets.Any(t => homes.Contains(t.Value.Home)) || next != null && homes.Contains(next.Home))) more |= homes.Add(line.Home);
                }
            }
            if (script.Entries.Count > 1) homes.Add(script);
            var added = new List<ScriptLine>();
            foreach (var part in homes.OrderBy(h => h != script))
            {
                var lines = _lines.Where(l => l.Home == part && reach.Contains(l) && !IsOwn(l)).ToList();
                var place = new ScriptHome { Reach = new HashSet<ScriptLine>() };
                for (int i = 0; i < lines.Count; i++)
                {
                    var copy = lines[i].Clone();
                    copy.Home = place;
                    copies.Add(lines[i], copy);
                    added.Add(copy);
                    if (copy.Ends) continue;
                    // What comes behind is not always copied.
                    int next = Place(lines[i]) + 1;
                    if (next >= _lines.Count || i + 1 < lines.Count && _lines[next] == lines[i + 1]) continue;
                    if (Format.LongJumpCommand == null) throw new InvalidOperationException("This cannot be copied, because these scripts have no command for a jump to any place.");
                    added.Add(new ScriptLine(Format, Format.LongJumpCommand, CreateJump(_lines[next])) { Home = place }.With(Format.LongJumpCommand.Arguments[0], _lines[next]));
                }
            }
            foreach (var line in added)
                foreach (var target in line.Targets.Where(t => copies.ContainsKey(t.Value)).ToList()) line.SetTarget(target.Key, copies[target.Value]);
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                var line = _lines[i];
                if (line.Command == null || !reach.Contains(line) || !IsOwn(line)) continue;
                foreach (var target in line.Targets.Where(t => copies.ContainsKey(t.Value)).ToList()) line.SetTarget(target.Key, copies[target.Value]);
                if (!line.Ends && i + 1 < _lines.Count && copies.TryGetValue(_lines[i + 1], out var next))
                    _lines.Insert(i + 1, new ScriptLine(Format, Format.LongJumpCommand, CreateJump(next)) { Home = line.Home }.With(Format.LongJumpCommand.Arguments[0], next));
            }
            if (copies.TryGetValue(entry.Start, out var start)) entry.Start = start;
            _lines.AddRange(added);
            RemoveAbandoned();
            return copies.TryGetValue(home.Start, out var first) ? first : added[0];
        }

        /// <summary>Replaces a whole stretch of commands by bytes, which have to be complete commands.</summary>
        public void ReplaceBytes(ScriptHome home, byte[] bytes)
        {
            var old = _lines.Where(l => l.Home == home && l.Command != null).ToList();
            int start = home.Start.Address, end = start + bytes.Length, longer = bytes.Length - old.Sum(l => l.Length);
            var lines = new List<ScriptLine>();
            for (int at = 0; at < bytes.Length;)
            {
                var line = ScriptLine.Read(Format, bytes, at, bytes.Length) ?? throw new InvalidOperationException(
                    $"There is no complete command at “{HexConvert.ToHexString(bytes.Skip(at).ToArray(), 6)}”, after {lines.Count} command(s).");
                line.Address = start + at;
                line.Home = home;
                lines.Add(line);
                at += line.Length;
            }
            if (lines.Count == 0) throw new InvalidOperationException("A script needs at least one command.");
            foreach (var line in lines)
                foreach (var jump in line.Arguments.Where(a => a.IsJump).ToList())
                {
                    int address = line.FindTarget(jump);
                    if (address < 0) continue;
                    // What is behind the script has moved by the difference.
                    bool isInside = address >= start && address < end;
                    var target = isInside ? lines.FirstOrDefault(l => l.Address == address) : At(jump.Type == ScriptArgumentType.Skip && address >= end ? address - longer : address);
                    line.SetTarget(jump, target ?? throw new InvalidOperationException($"“{line.Command.Name}”, command {lines.IndexOf(line) + 1}, does not jump to the start of a command."));
                }
            foreach (var line in _lines.Except(old).ToList())
                foreach (var target in line.Targets.Where(t => old.Contains(t.Value)).ToList())
                    line.SetTarget(target.Key, lines.FirstOrDefault(l => l.Address == target.Value.Address)
                        ?? throw new InvalidOperationException($"Another script goes to the command at {target.Value.Address:X4}. There has to be a command at the same place."));
            foreach (var entry in Entries.Where(e => old.Contains(e.Start))) entry.Start = lines[0];
            int place = Place(old[0]);
            foreach (var line in old) _lines.Remove(line);
            _lines.InsertRange(place, lines);
            home.Start = lines[0];
        }

        #endregion

        #region Writing

        /// <summary>Refuses scripts which would run into something else.</summary>
        internal void Check()
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (line.Command == null || line.Ends) continue;
                var next = i + 1 < _lines.Count ? _lines[i + 1] : null;
                if (next?.Command != null && (next.Home == line.Home || _passages.Contains(Tuple.Create(line.Home, next.Home)))) continue;
                throw new InvalidOperationException("The script has no end. After its last command the game would run into other data. The last one has to be a command such as “"
                    + string.Join("” or “", Format.Commands.Where(c => c.Ends && !c.IsUnknown).Take(2).Select(c => c.Name)) + "”.");
            }
        }

        /// <summary>Gives every command its address, and adds long jumps where a short one does not get far enough.</summary>
        /// <returns>The bytes from the start of the scripts on.</returns>
        internal byte[] Assemble()
        {
            Check();
            for (int rounds = 0; ; rounds++)
            {
                int at = Format.Start;
                foreach (var line in _lines)
                {
                    line.Address = at;
                    at += line.Length;
                }
                // Behind the end of the bank there are no addresses anymore.
                if (at > Format.Banks.WindowEnd) throw new ScriptSpaceException(at - Format.Banks.WindowEnd);
                ScriptLine tooFar = null;
                ScriptArgumentFormat which = null;
                foreach (var line in _lines)
                {
                    foreach (var target in line.Targets)
                    {
                        if (line.FindValue(target.Key, target.Value) is long value) line.Write(target.Key, value);
                        else if (tooFar == null)
                        {
                            tooFar = line;
                            which = target.Key;
                        }
                    }
                }
                if (tooFar == null) return _lines.SelectMany(l => l.Bytes).ToArray();
                if (rounds > _lines.Count) throw new InvalidOperationException("The jumps in the scripts do not fit.");
                AddLongJump(tooFar, which);
            }
        }

        private void AddLongJump(ScriptLine line, ScriptArgumentFormat argument)
        {
            var target = line.GetTarget(argument);
            if (Format.LongJumpCommand == null) throw new InvalidOperationException($"“{line.Command.Name}” cannot jump that far.");
            var address = Format.LongJumpCommand.Arguments[0];
            int length = Format.CodeLength + address.Length, place = Place(line), gap = -1;
            for (int i = place + 1; i < _lines.Count; i++)
            {
                if (line.FindValue(argument, _lines[i]) == null && _lines[i].Address > line.Address + line.Length + argument.LargestNumber / 2) break;
                // Somebody else may go there already.
                if (_lines[i].Command == Format.LongJumpCommand && _lines[i].GetTarget(address) == target && line.FindValue(argument, _lines[i]) != null)
                {
                    line.SetTarget(argument, _lines[i]);
                    return;
                }
                // Behind a command which ends, nobody runs into the jump. Some room is left for others.
                if (_lines[i].Ends && _lines[i].Command != null && _lines[i].Address + _lines[i].Length - line.Address < argument.LargestNumber - length * 4) gap = i + 1;
            }
            var jump = Create(Format.LongJumpCommand, target);
            jump.Home = line.Home;
            if (gap >= 0) _lines.Insert(gap, jump);
            else
            {
                if (line.Ends) _lines.Insert(place + 1, jump);
                else
                {
                    // The commands in front of it go around the jump.
                    var next = _lines[place + 1];
                    var around = Create(Format.LongJumpCommand, next);
                    around.Home = line.Home;
                    _lines.InsertRange(place + 1, new[] { around, jump });
                }
            }
            line.SetTarget(argument, jump);
        }

        #endregion
    }

    internal static class ScriptLineExtensions
    {
        public static ScriptLine With(this ScriptLine line, ScriptArgumentFormat argument, ScriptLine target)
        {
            line.SetTarget(argument, target);
            return line;
        }
    }
}
