using System.Collections.Generic;
using Newtonsoft.Json;

namespace HexTools.Core
{
    /// <summary>A named location in the ROM.</summary>
    public class DefinitionItem
    {
        // Written after the properties of derived types, like in the existing files.
        [JsonProperty(Order = 1)]
        public string Offset { get; set; }

        [JsonProperty(Order = 2)]
        public string Name { get; set; }

        [JsonIgnore]
        public int Address
        {
            get => HexConvert.ToInt(Offset);
            set => Offset = HexConvert.ToAddress(value);
        }
    }

    public sealed class DefinitionTable
    {
        public string Offset { get; set; }
    }

    /// <summary>The content of a definition file: a list of locations with an optional common base.</summary>
    public class DefinitionData<T> where T : DefinitionItem
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public DefinitionTable Table { get; set; }

        public List<T> List { get; set; } = new List<T>();
    }
}
