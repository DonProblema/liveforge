#nullable enable
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace Liveforge.Client
{
    /// <summary>The API's JSON conventions: camelCase names, enums as strings, ISO 8601 dates with offsets.</summary>
    internal static class Json
    {
        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            Converters = { new TolerantEnumConverter() },
            DateParseHandling = DateParseHandling.DateTimeOffset,
            NullValueHandling = NullValueHandling.Ignore,
            MissingMemberHandling = MissingMemberHandling.Ignore,
        };

        public static string Serialize(object value) => JsonConvert.SerializeObject(value, Settings);

        public static T Deserialize<T>(string json) =>
            JsonConvert.DeserializeObject<T>(json, Settings) ?? throw new JsonSerializationException($"Expected a {typeof(T).Name}, got null.");

        public static JsonSerializer Serializer { get; } = JsonSerializer.Create(Settings);

        /// <summary>
        /// Enums as strings, like the API. A value this SDK version does not know (the server added it later) reads
        /// as the enum's <c>Unknown</c> member where there is one, so old game builds keep working.
        /// </summary>
        private sealed class TolerantEnumConverter : StringEnumConverter
        {
            public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
            {
                try
                {
                    return base.ReadJson(reader, objectType, existingValue, serializer);
                }
                catch (JsonSerializationException)
                {
                    var enumType = Nullable.GetUnderlyingType(objectType) ?? objectType;
                    if (reader.TokenType == JsonToken.String && Enum.IsDefined(enumType, "Unknown"))
                    {
                        return Enum.Parse(enumType, "Unknown");
                    }

                    throw;
                }
            }
        }
    }
}
