using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace HexTools.Core
{
    /// <summary>
    /// A JSON definition file next to the application, with a built-in default to go back to.
    /// </summary>
    public sealed class DefinitionFile<T> : IDefinitionFile where T : DefinitionItem, new()
    {
        private readonly byte[] _default;
        private DefinitionData<T> _data;
        private IReadOnlyList<SourceItem> _items;

        public DefinitionFile(string path, byte[] defaultContent)
        {
            Path = path;
            _default = defaultContent;
            Reload();
        }

        public string Path { get; }

        /// <summary>Set when the file could not be read and the default is used instead.</summary>
        public string LoadError { get; private set; }

        public IReadOnlyList<T> List => _data.List;
        public IReadOnlyList<SourceItem> Items => _items;
        public int TableOffset => HexConvert.ToInt(_data.Table?.Offset);
        public event EventHandler Changed;
        public Func<int, int?> FindMoved { get; set; }
        public Func<int, int, bool> IsOutdated { get; set; }

        /// <summary>Reads the file again, for example after it was edited in a text editor.</summary>
        public void Reload()
        {
            LoadError = null;
            DefinitionData<T> data = null;
            if (File.Exists(Path))
            {
                try { data = Parse(File.ReadAllBytes(Path)); }
                catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException || ex is FormatException)
                {
                    LoadError = $"{System.IO.Path.GetFileName(Path)}: {ex.Message}";
                }
            }
            _data = data ?? Parse(_default);
            Refresh();
        }

        private static DefinitionData<T> Parse(byte[] content)
        {
            using (var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, true))
            {
                var data = JsonConvert.DeserializeObject<DefinitionData<T>>(reader.ReadToEnd());
                if (data?.List == null) throw new FormatException("The file has no list.");
                data.List.RemoveAll(item => item == null || item.Offset == null && item.Name == null);
                foreach (var item in data.List) HexConvert.ToInt(item.Offset);
                return data;
            }
        }

        private void Refresh()
        {
            Follow();
            _items = _data.List.Select((item, i) => new SourceItem(i, item.Name ?? "", item.Offset == null ? (int?)null : item.Address)).ToList();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void RefreshMoved()
        {
            var before = _data.List.Select(i => i.Address).ToList();
            Follow();
            if (!before.SequenceEqual(_data.List.Select(i => i.Address))) Refresh();
        }

        private void Follow()
        {
            if (FindMoved == null) return;
            var defaults = Parse(_default).List;
            for (int i = 0; i < _data.List.Count; i++)
            {
                var item = _data.List[i];
                item.MovedTo = item.Offset == null ? null : FindMoved(HexConvert.ToInt(item.Offset));
                if (item.MovedTo != null || item.Offset == null || i >= defaults.Count || defaults[i].Offset == null) continue;
                // A renamed entry is still the same one when the list was not changed otherwise.
                if (defaults[i].Name != item.Name && (defaults.Count != _data.List.Count || _data.List.Any(d => d.Offset == defaults[i].Offset))) continue;
                // Older versions wrote the new address into the list, where it is wrong for every other ROM.
                int original = HexConvert.ToInt(defaults[i].Offset), address = HexConvert.ToInt(item.Offset);
                int? moved = FindMoved(original);
                // The data can have been moved again since then.
                if (original == address || moved != address && IsOutdated?.Invoke(original, address) != true) continue;
                item.Offset = defaults[i].Offset;
                item.MovedTo = moved;
            }
        }

        /// <summary>Saves the file and tells everybody who shows it.</summary>
        public void Commit()
        {
            var settings = new JsonSerializerSettings();
            var text = new StringBuilder("{\r\n");
            if (_data.Table != null) text.Append($"\t\"Table\": {{ \"Offset\": {JsonConvert.ToString(_data.Table.Offset)} }},\r\n");
            text.Append("\t\"List\": [\r\n");
            // One item per line keeps the files easy to read and compare.
            text.Append(string.Join(",\r\n", _data.List.Select(item => "\t\t" + OneLine(item, settings))));
            text.Append("\r\n\t]\r\n}\r\n");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            File.WriteAllText(Path, text.ToString(), new UTF8Encoding(false));
            Refresh();
        }

        private static string OneLine(T item, JsonSerializerSettings settings)
        {
            using (var writer = new StringWriter())
            using (var json = new JsonTextWriter(writer))
            {
                JsonSerializer.Create(settings).Serialize(json, item);
                var parsed = Newtonsoft.Json.Linq.JObject.Parse(writer.ToString());
                return "{ " + string.Join(", ", parsed.Properties().Select(p => $"\"{p.Name}\": {p.Value.ToString(Formatting.None)}")) + " }";
            }
        }

        private static T Clone(T item) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(item));

        public string AddressText(int index) => _data.List[index].Offset;

        public bool Rename(int index, string name)
        {
            if (_data.List[index].Name == name) return false;
            _data.List[index].Name = name;
            Commit();
            return true;
        }

        public bool SetAddress(int index, int address)
        {
            var item = _data.List[index];
            if (item.Offset != null && item.Address == address) return false;
            // Keeps the number of digits used in the file.
            item.MovedTo = null;
            item.Offset = HexConvert.ToAddress(address, Math.Max(4, (item.Offset?.Length ?? 8) - 2));
            Commit();
            return true;
        }

        public void Insert(int index)
        {
            _data.List.Insert(index, NewItem(index));
            Commit();
        }

        // A copy of the item before it is a better start than address 0.
        private T NewItem(int index)
        {
            var item = index > 0 ? Clone(_data.List[index - 1]) : new T { Offset = "0x000000" };
            item.Name = $"Index {index + 1:D3}";
            return item;
        }

        public void Remove(int index)
        {
            if (_data.List.Count <= 1) return;
            _data.List.RemoveAt(index);
            Commit();
        }

        public void Move(int from, int to)
        {
            if (from == to) return;
            var item = _data.List[from];
            _data.List.RemoveAt(from);
            _data.List.Insert(to, item);
            Commit();
        }

        public void Resize(int count)
        {
            count = Math.Max(1, count);
            if (count == _data.List.Count) return;
            if (count < _data.List.Count) _data.List.RemoveRange(count, _data.List.Count - count);
            while (_data.List.Count < count) _data.List.Add(NewItem(_data.List.Count));
            Commit();
        }

        public bool ResetItem(int index)
        {
            var defaults = Parse(_default).List;
            if (index >= defaults.Count) return false;
            _data.List[index] = defaults[index];
            Commit();
            return true;
        }

        public void ResetAll()
        {
            _data = Parse(_default);
            Commit();
        }
    }
}
