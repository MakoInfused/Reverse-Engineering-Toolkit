using System;
using System.Collections.Generic;

namespace HexTools.Core
{
    /// <summary>Describes who made an edit. Used for the status bar and the history viewer.</summary>
    public interface IChangeSource
    {
        /// <summary>The field, such as "Battle Power".</summary>
        string ChangeName { get; }

        /// <summary>Where the field lives, such as "Battlers - Goku".</summary>
        string ChangeOwner { get; }
    }

    /// <summary>A plain change source for code that is not a field.</summary>
    public sealed class ChangeSource : IChangeSource
    {
        public ChangeSource(string name, string owner)
        {
            ChangeName = name;
            ChangeOwner = owner;
        }

        public string ChangeName { get; }
        public string ChangeOwner { get; }
    }

    public enum RomChangeKind { Edit, Undo, Redo }

    public sealed class RomChangedEventArgs : EventArgs
    {
        public RomChangedEventArgs(RomChange change, RomChangeKind kind)
        {
            Change = change;
            Kind = kind;
        }

        public RomChange Change { get; }
        public RomChangeKind Kind { get; }
    }

    /// <summary>One undoable edit, together with any edits that depend on it.</summary>
    public sealed class RomChange : EventArgs
    {
        private readonly RomDocument _rom;
        private readonly List<RomChange> _linked = new List<RomChange>();
        private readonly int _lengthBefore;
        private readonly int _lengthAfter;

        internal RomChange(RomDocument rom, IChangeSource source, int offset, byte[] before, byte[] after, int lengthBefore, int lengthAfter)
        {
            _rom = rom;
            Source = source;
            Name = source?.ChangeName ?? "Unknown";
            Owner = source?.ChangeOwner ?? "Unknown";
            Offset = offset;
            Before = before;
            After = after;
            _lengthBefore = lengthBefore;
            _lengthAfter = lengthAfter;
            Time = DateTime.Now;
        }

        internal static RomChange ForResize(RomDocument rom, IChangeSource source, byte[] data, int newLength)
        {
            int offset = Math.Min(data.Length, newLength);
            var before = new byte[data.Length - offset];
            Buffer.BlockCopy(data, offset, before, 0, before.Length);
            return new RomChange(rom, source, offset, before, new byte[newLength - offset], data.Length, newLength);
        }

        public IChangeSource Source { get; }
        public string Name { get; }
        public string Owner { get; }
        public int Offset { get; }
        public byte[] Before { get; }
        public byte[] After { get; }
        public DateTime Time { get; }
        public IReadOnlyList<RomChange> Linked => _linked;

        public string OffsetText => $"0x{Offset:X6}";
        public string BeforeText => HexConvert.ToHexString(Before, 32);
        public string AfterText => HexConvert.ToHexString(After, 32);
        public string Summary => Before.Length == 0 && After.Length == 0
            ? $"{Name}: {_linked.Count} writes"
            : $"{OffsetText}: {BeforeText} → {AfterText}";
        public string Author => $"{Name} in {Owner} at {Time:T} on {Time:d}";

        /// <summary>Attaches a write to this change. Offsets include the header.</summary>
        public void AlsoWrite(int offset, byte[] bytes) => _rom.Write(Source, offset, bytes);

        /// <summary>Attaches a resize to this change.</summary>
        public void AlsoResize(int newLength) => _rom.Resize(Source, newLength);

        internal void Attach(RomChange change) => _linked.Add(change);

        internal void Apply(bool forward)
        {
            if (forward)
            {
                _rom.Patch(Offset, After, _lengthAfter);
                foreach (var change in _linked) change.Apply(true);
            }
            else
            {
                for (int i = _linked.Count - 1; i >= 0; i--) _linked[i].Apply(false);
                _rom.Patch(Offset, Before, _lengthBefore);
            }
        }
    }
}
