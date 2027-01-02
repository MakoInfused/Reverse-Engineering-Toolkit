using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Wpf
{
    public enum ListSorting { Number, Name, Own }

    /// <summary>
    /// In which order a <see cref="RecordPage"/> shows its list. This is only for the user: the entries keep their numbers, so nothing in the ROM changes.
    /// The editor can keep the orders with its settings.
    /// </summary>
    public sealed class ListOrder
    {
        private static readonly Dictionary<string, ListOrder> Orders = new Dictionary<string, ListOrder>();

        public ListSorting Sorting { get; set; }

        /// <summary>Numbers of the entries for <see cref="ListSorting.Own"/>. Entries which are missing go behind the one which has the number in front of them.</summary>
        public List<int> Own { get; set; }

        /// <summary>Gets the name of a list. May return null.</summary>
        public static Func<string, ListOrder> Load { get; set; } = list => Orders.TryGetValue(list, out var order) ? order : null;
        public static Action<string, ListOrder> Save { get; set; } = (list, order) => Orders[list] = order;

        public IEnumerable<RecordItem> Sort(IEnumerable<RecordItem> items)
        {
            if (Sorting == ListSorting.Name) return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Index);
            if (Sorting != ListSorting.Own || Own == null) return items;
            var left = items.ToList();
            var result = new List<RecordItem>();
            foreach (int number in Own)
            {
                int at = left.FindIndex(i => i.Index == number);
                if (at < 0) continue;
                result.Add(left[at]);
                left.RemoveAt(at);
            }
            foreach (var item in left) result.Insert(result.FindIndex(i => i.Index == item.Index - 1) is int before && before >= 0 ? before + 1 : result.Count, item);
            return result;
        }
    }
}
