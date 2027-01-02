using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>
    /// The open ROM: its bytes, undo history and change notifications.
    /// Everything that edits a ROM goes through <see cref="Write"/>, whatever UI is on top.
    /// </summary>
    public sealed class RomDocument
    {
        /// <summary>The document the editor is working on. There is only ever one ROM open at a time.</summary>
        public static RomDocument Current { get; } = new RomDocument();

        private byte[] _data = new byte[0];
        private byte[] _saved = new byte[0];
        private readonly Stack<RomChange> _undo = new Stack<RomChange>();
        private readonly Stack<RomChange> _redo = new Stack<RomChange>();
        private RomChange _open;
        private BankLayout _layout;

        public RomDocument() => FreeSpace = new FreeSpaceMap(this);

        /// <summary>Space that looks unused.</summary>
        public FreeSpaceMap FreeSpace { get; }

        /// <summary>Size of the copier header: 0x200 for headered ROMs, otherwise 0.</summary>
        public int HeaderSize { get; private set; }

        /// <summary>How the console shows this ROM. The editor passes it to <see cref="Open"/>, nothing here guesses it.</summary>
        public BankLayout Layout => _layout ?? ExpectedLayout ?? throw new InvalidOperationException("The layout of this ROM is not known, so its addresses cannot be converted.");

        /// <summary>Used while no ROM is open, for example for lists with addresses. The editor sets it when it is only for one game.</summary>
        public BankLayout ExpectedLayout { get; set; }

        public int Length => _data.Length;
        public bool IsOpen => _data.Length > 0;
        public bool CanUndo => !IsPreview && _undo.Count > 0;
        public bool CanRedo => !IsPreview && _redo.Count > 0;
        public bool HasUnsavedChanges => IsOpen && !BytesEqual(_own?.Data ?? _data, _saved);

        /// <summary>Applied changes, oldest first.</summary>
        public IReadOnlyList<RomChange> History => _undo.Reverse().ToList();

        /// <summary>Raised after a ROM was opened or closed.</summary>
        public event EventHandler Reset;

        /// <summary>
        /// Raised for a new edit before it is recorded. Handlers may use <see cref="RomChange.AlsoWrite"/> and
        /// <see cref="RomChange.AlsoResize"/> to attach dependent edits, which are then undone together.
        /// Not raised for undo and redo.
        /// </summary>
        public event EventHandler<RomChange> Editing;

        /// <summary>Raised after the bytes changed for any reason, including undo and redo.</summary>
        public event EventHandler<RomChangedEventArgs> Changed;

        /// <summary>The live bytes. Treat as read only: writing here bypasses undo.</summary>
        public byte[] Data => _data;

        #region Preview

        /// <summary>The open ROM while another one is shown.</summary>
        private sealed class OwnData
        {
            public byte[] Data;
            public int Header;
            public BankLayout Layout;
        }

        private OwnData _own;

        /// <summary>For the user, when an edit was refused.</summary>
        public const string PreviewMessage = "This is the original ROM, which can only be viewed. Go back to your version to change something.";

        /// <summary>True while another ROM is shown instead of the open one. Nothing can be changed then, and undo waits.</summary>
        public bool IsPreview => _own != null;

        /// <summary>True during the <see cref="Reset"/> which only switches between the open ROM and the one of the preview.</summary>
        public bool IsSwitching { get; private set; }

        /// <summary>Raised before another ROM is shown, or the open one again.</summary>
        public event EventHandler Switching;

        /// <summary>Raised when something tried to change the ROM of the preview.</summary>
        public event EventHandler Refused;

        /// <summary>Shows another ROM, such as the one without the changes. The open one stays as it is, with its history.</summary>
        public void BeginPreview(byte[] data, BankLayout layout = null)
        {
            if (!IsOpen || IsPreview) return;
            int header = FindHeader(data);
            Switch(() =>
            {
                _own = new OwnData { Data = _data, Header = HeaderSize, Layout = _layout };
                _data = (byte[])data.Clone();
                HeaderSize = header;
                _layout = layout;
            });
        }

        /// <summary>Shows the open ROM again. Everything which writes files calls this first.</summary>
        public void EndPreview()
        {
            if (IsPreview) Switch(RestoreOwn);
        }

        private void RestoreOwn()
        {
            _data = _own.Data;
            HeaderSize = _own.Header;
            _layout = _own.Layout;
            _own = null;
        }

        private void Switch(Action action)
        {
            Switching?.Invoke(this, EventArgs.Empty);
            action();
            IsSwitching = true;
            try { Reset?.Invoke(this, EventArgs.Empty); }
            finally { IsSwitching = false; }
        }

        /// <summary>Returns true when nothing can be changed now, and tells the user.</summary>
        internal bool Refuse()
        {
            if (!IsPreview) return false;
            Refused?.Invoke(this, EventArgs.Empty);
            return true;
        }

        #endregion

        private static int FindHeader(byte[] data)
        {
            if (data == null || data.Length == 0) throw new InvalidDataException("The file is empty.");
            switch (data.Length % 0x400)
            {
                case 0x000: return 0;
                case 0x200: return 0x200;
                default: throw new InvalidDataException("The file is not a valid SNES ROM.");
            }
        }

        /// <param name="layout">Needed for everything which follows pointers. See <see cref="SnesCartridge"/> for SNES games.</param>
        public void Open(byte[] data, BankLayout layout = null)
        {
            int header = FindHeader(data);
            _own = null;
            _data = data;
            HeaderSize = header;
            _layout = layout;
            _undo.Clear();
            _redo.Clear();
            _saved = (byte[])_data.Clone();
            Reset?.Invoke(this, EventArgs.Empty);
        }

        public void Close()
        {
            _own = null;
            _data = new byte[0];
            _saved = _data;
            _layout = null;
            HeaderSize = 0;
            _undo.Clear();
            _redo.Clear();
            Reset?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Raised after the current bytes were written to a file.</summary>
        public event EventHandler Saved;

        public void MarkSaved()
        {
            if (IsPreview) throw new InvalidOperationException(PreviewMessage);
            _saved = (byte[])_data.Clone();
            Saved?.Invoke(this, EventArgs.Empty);
        }

        public bool CanRead(int offset, int length) =>
            offset >= 0 && length >= 0 && (long)offset + length <= _data.Length;

        /// <summary>Copies bytes out of the ROM. <paramref name="offset"/> is a file offset, header included.</summary>
        public byte[] Read(int offset, int length)
        {
            if (!CanRead(offset, length))
                throw new RomRangeException(offset, length, _data.Length);
            var buffer = new byte[length];
            Buffer.BlockCopy(_data, offset, buffer, 0, length);
            return buffer;
        }

        /// <summary>
        /// Finds the first match of <paramref name="pattern"/> at or after <paramref name="offset"/>.
        /// Null entries match any byte. Returns -1 when there is no match.
        /// </summary>
        public int Find(int offset, byte?[] pattern)
        {
            if (offset < 0 || pattern.Length == 0) return -1;
            for (int i = offset; i <= _data.Length - pattern.Length; i++)
            {
                int n = 0;
                while (n < pattern.Length && (!pattern[n].HasValue || pattern[n].Value == _data[i + n])) n++;
                if (n == pattern.Length) return i;
            }
            return -1;
        }

        public int Find(int offset, params byte[] pattern) =>
            Find(offset, pattern.Select(b => (byte?)b).ToArray());

        /// <summary>
        /// Writes bytes and records the edit for undo. Returns null when nothing changed.
        /// </summary>
        public RomChange Write(IChangeSource source, int offset, byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            var before = Read(offset, bytes.Length);
            if (BytesEqual(before, bytes) || Refuse()) return null;
            return Record(new RomChange(this, source, offset, before, (byte[])bytes.Clone(), _data.Length, _data.Length));
        }

        /// <summary>Grows (zero filled) or shrinks the ROM, recorded for undo.</summary>
        public RomChange Resize(IChangeSource source, int newLength)
        {
            if (newLength <= 0) throw new ArgumentOutOfRangeException(nameof(newLength));
            if (newLength == _data.Length || Refuse()) return null;
            return Record(RomChange.ForResize(this, source, _data, newLength));
        }

        /// <summary>Runs several writes as one undo step.</summary>
        public void Group(IChangeSource source, Action<RomDocument> edits)
        {
            if (Refuse()) return;
            if (_open != null) { edits(this); return; }
            var group = new RomChange(this, source, 0, new byte[0], new byte[0], _data.Length, _data.Length);
            _open = group;
            try
            {
                edits(this);
                if (group.Linked.Count > 0) Editing?.Invoke(this, group);
            }
            catch
            {
                group.Apply(false);
                throw;
            }
            finally { _open = null; }
            if (group.Linked.Count > 0) Push(group);
        }

        private RomChange Record(RomChange change)
        {
            change.Apply(true);
            if (_open != null)
            {
                _open.Attach(change);
                return change;
            }

            // Anything written by a handler belongs to this change.
            _open = change;
            try { Editing?.Invoke(this, change); }
            catch
            {
                change.Apply(false);
                throw;
            }
            finally { _open = null; }
            Push(change);
            return change;
        }

        private void Push(RomChange change)
        {
            _undo.Push(change);
            _redo.Clear();
            Changed?.Invoke(this, new RomChangedEventArgs(change, RomChangeKind.Edit));
        }

        public void Undo()
        {
            if (!CanUndo) return;
            var change = _undo.Pop();
            change.Apply(false);
            _redo.Push(change);
            Changed?.Invoke(this, new RomChangedEventArgs(change, RomChangeKind.Undo));
        }

        public void Redo()
        {
            if (!CanRedo) return;
            var change = _redo.Pop();
            change.Apply(true);
            _undo.Push(change);
            Changed?.Invoke(this, new RomChangedEventArgs(change, RomChangeKind.Redo));
        }

        internal void Patch(int offset, byte[] bytes, int length)
        {
            if (length != _data.Length) Array.Resize(ref _data, length);
            Buffer.BlockCopy(bytes, 0, _data, offset, bytes.Length);
        }

        internal static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }
    }

    public sealed class RomRangeException : Exception
    {
        public RomRangeException(int offset, int length, int romLength)
            : base(offset < 0
                ? "This does not point to a place in the ROM."
                : $"0x{offset:X6} (+{length} bytes) is outside of the ROM, which is 0x{romLength:X} bytes long.") { }
    }
}
