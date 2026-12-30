using System;
using Newtonsoft.Json;

namespace HexTools.Core
{
    /// <summary>Lets numbers in JSON files be written as "0x1F" or as normal numbers.</summary>
    public sealed class HexNumberConverter : JsonConverter
    {
        public override bool CanConvert(Type type) => type == typeof(int) || type == typeof(long) || type == typeof(int?);
        public override bool CanWrite => false;

        public override object ReadJson(JsonReader reader, Type type, object value, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return type == typeof(int?) ? (object)null : 0;
            int number = reader.TokenType == JsonToken.String ? HexConvert.ToInt((string)reader.Value) : Convert.ToInt32(reader.Value);
            return type == typeof(long) ? (object)(long)number : number;
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) => throw new NotSupportedException();
    }
}
