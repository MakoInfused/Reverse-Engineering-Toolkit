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

    /// <summary>An <see cref="IItemSource"/> the user can edit, backed by a definition file.</summary>
    public interface IDefinitionFile : IItemSource
    {
        /// <summary>Base for text and other tables, 0 when there is none.</summary>
        int TableOffset { get; }

        /// <summary>Gets an address of the list and returns the one for the open ROM, or null when it is the same.</summary>
        Func<int, int?> FindMoved { get; set; }

        /// <summary>Gets the standard address of an entry and the one it has in the list instead. Returns true when the second one is left over from another ROM, so that the standard address is right.</summary>
        Func<int, int, bool> IsOutdated { get; set; }

        /// <summary>Asks <see cref="FindMoved"/> again for every item.</summary>
        void RefreshMoved();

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
