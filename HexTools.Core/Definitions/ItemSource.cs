using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    public sealed class SourceItem
    {
        public SourceItem(int index, string name, int? address, bool enabled = true)
        {
            Index = index;
            Name = name;
            Address = address;
            Enabled = enabled;
        }

        public int Index { get; }
        public string Name { get; }

        /// <summary>Location of the item, when it has one.</summary>
        public int? Address { get; }
        public bool Enabled { get; }
    }

    /// <summary>A list of names, used to pick records and to fill drop-downs.</summary>
    public interface IItemSource
    {
        IReadOnlyList<SourceItem> Items { get; }
        event EventHandler Changed;
    }

    /// <summary>A list which never changes.</summary>
    public sealed class StaticItemSource : IItemSource
    {
        public StaticItemSource(IEnumerable<string> names) =>
            Items = names.Select((name, i) => new SourceItem(i, name, null)).ToList();

        public IReadOnlyList<SourceItem> Items { get; }
        public event EventHandler Changed { add { } remove { } }
    }

    /// <summary>
    /// A list of the ROM itself which can get more entries at its end. Everything goes through the ROM, so it can be undone.
    /// Entries keep their numbers. One which was removed leaves a gap, which is not enabled, and the next new one fills it.
    /// </summary>
    public interface IGrowingList : IItemSource
    {
        /// <summary>Adds an entry and returns its number.</summary>
        /// <param name="like">The entry which is selected, for lists where a new one starts as a copy.</param>
        /// <exception cref="InvalidOperationException">There is no room. The message is for the user.</exception>
        int Add(int like);

        /// <summary>Only for entries which were added.</summary>
        bool CanRemove(int index);
        void Remove(int index);

        /// <summary>Returns false when it is the same name.</summary>
        bool Rename(int index, string name);
    }

    /// <summary>
    /// Entries of a definition file which are not in the file, because they only exist in the open ROM. They are shown behind the other ones,
    /// and new entries of the list become part of them. When it is an <see cref="IGrowingList"/> too, pages which do not edit the file can still add and remove them.
    /// </summary>
    public interface IListAddition
    {
        /// <summary>They have to be of the type of the file. The offsets are like in the file.</summary>
        IReadOnlyList<DefinitionItem> Items { get; }
        event EventHandler Changed;

        /// <summary>Adds an entry.</summary>
        /// <param name="like">The entry of the list which is selected, or null.</param>
        /// <exception cref="InvalidOperationException">There is no room, or it is not possible. The message is for the user.</exception>
        void Add(DefinitionItem like);
        void Remove(int number);

        /// <summary>Keeps the entries like this, after one of them was changed.</summary>
        void Save(IReadOnlyList<DefinitionItem> items);
    }

    /// <summary>An <see cref="IItemSource"/> the user can edit, backed by a definition file.</summary>
    public interface IDefinitionFile : IItemSource
    {
        /// <summary>Base for text and other tables, 0 when there is none.</summary>
        int TableOffset { get; }

        /// <summary>Gets an address of the list and returns the one for the open ROM, or null when it is the same.</summary>
        Func<int, int?> FindMoved { get; set; }

        /// <summary>Gets the standard address of an entry and the one it has in the list instead. Returns true when the second one is left over from another ROM, so that the standard address is right.</summary>
        Func<int, int, bool> IsOutdated { get; set; }

        /// <summary>Entries which are in the ROM instead of the file. Null when there is nothing like that.</summary>
        IListAddition Addition { get; set; }

        /// <summary>Entries of the file. All others are in the <see cref="Addition"/>.</summary>
        int FileCount { get; }

        /// <summary>Asks <see cref="FindMoved"/> again for every item.</summary>
        void RefreshMoved();

        /// <summary>The entry itself, with everything the file has about it.</summary>
        DefinitionItem ItemAt(int index);
        string AddressText(int index);
        bool Rename(int index, string name);
        bool SetAddress(int index, int address);
        void Insert(int index);
        void Remove(int index);
        void Move(int from, int to);
        bool ResetItem(int index);
        void ResetAll();
        void Resize(int count);
        void Reload();
    }

    /// <summary>All lists by name. The UI refers to lists by these names.</summary>
    public static class DefinitionCatalog
    {
        private static readonly Dictionary<string, IItemSource> Sources = new Dictionary<string, IItemSource>(StringComparer.OrdinalIgnoreCase);

        public static void Register(string name, IItemSource source) => Sources[name] = source;

        /// <summary>Null when the name is not registered, which is normal in the XAML designer.</summary>
        public static IItemSource Find(string name) =>
            name != null && Sources.TryGetValue(name.Trim(), out var source) ? source : null;

        public static IDefinitionFile Get(string name) =>
            Find(name) as IDefinitionFile ?? throw new InvalidOperationException($"There is no definition file named \"{name}\".");
    }
}
