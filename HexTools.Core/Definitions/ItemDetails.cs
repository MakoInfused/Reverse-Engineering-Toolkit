using System;

namespace HexTools.Core
{
    /// <summary>
    /// What can be told about the items of a list from the open ROM, such as the beginning of a text. It is shown behind the names,
    /// so that these do not have to say everything, and it is right for changed ROMs too.
    /// </summary>
    public static class ItemDetails
    {
        /// <summary>Gets the name of a list, and returns what describes an item by its number there. Null when there is nothing to tell about the list.</summary>
        public static Func<string, Func<int, string>> Find { get; set; } = list => null;

        /// <summary>Raised when the lists have to be shown again.</summary>
        public static event EventHandler Changed;
        public static void Update() => Changed?.Invoke(null, EventArgs.Empty);

        /// <summary>The name of an item with its details.</summary>
        public static string Describe(string list, SourceItem item)
        {
            string details = list == null ? null : Find(list.Trim())?.Invoke(item.Index);
            return string.IsNullOrEmpty(details) ? item.Name : string.IsNullOrEmpty(item.Name) ? details : $"{item.Name} \u2013 {details}";
        }
    }
}
