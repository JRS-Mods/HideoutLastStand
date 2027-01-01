using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;

namespace HideoutSiege
{
    /// <summary>
    /// System.Text.Json set to read and write as Newtonsoft did here: public fields too, names in any case. Anything of the
    /// game's in it (a hideout's info, an item) is read and written by the game's own JSON, with its converters.
    /// </summary>
    internal static class Json
    {
        internal static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Converters = { new GameTypes() },
        };

        internal static readonly JsonSerializerOptions Indented = new JsonSerializerOptions(Options) { WriteIndented = true };

        // Both are used off the game's thread too: one known to its runtime, for the game's types in what's read or written.
        internal static string Write(object value, bool indented = false)
        {
            using var attached = MainThread.AttachToIl2Cpp();
            return JsonSerializer.Serialize(value, value?.GetType() ?? typeof(object), indented ? Indented : Options);
        }

        internal static T Read<T>(string json)
        {
            if (string.IsNullOrEmpty(json)) return default;
            using var attached = MainThread.AttachToIl2Cpp();
            return JsonSerializer.Deserialize<T>(json, Options);
        }

        private static readonly JsonNodeOptions NodeOptions = new JsonNodeOptions { PropertyNameCaseInsensitive = true };
        private static readonly JsonDocumentOptions DocumentOptions = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        /// <summary>Text as a tree whose names match in any case. Null for "null".</summary>
        internal static JsonNode Parse(string json) => JsonNode.Parse(json, NodeOptions, DocumentOptions);

        /// <summary>An object (another mod's, say) as a tree whose names match in any case.</summary>
        internal static JsonNode Tree(object value) => value == null ? null : JsonSerializer.SerializeToNode(value, value.GetType(), Options);

        /// <summary>JSON read by the game, as one of its types.</summary>
        internal static object FromGame(string json, Type type)
        {
            var read = JsonExtensions.GetSerializer(null).Deserialize(new Il2CppSystem.IO.StringReader(json), Il2CppType.From(type));
            return read == null ? null : Activator.CreateInstance(type, read.Pointer);
        }

        /// <summary>One of the game's objects, as the game writes it.</summary>
        internal static string ToGame(Il2CppObjectBase value)
        {
            var writer = new Il2CppSystem.IO.StringWriter();
            JsonExtensions.GetSerializer(null).Serialize(writer, value.Cast<Il2CppSystem.Object>());
            return writer.ToString();
        }

        private sealed class GameTypes : JsonConverterFactory
        {
            public override bool CanConvert(Type type) => typeof(Il2CppObjectBase).IsAssignableFrom(type);

            public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
                (JsonConverter)Activator.CreateInstance(typeof(GameType<>).MakeGenericType(type));
        }

        private sealed class GameType<T> : JsonConverter<T> where T : Il2CppObjectBase
        {
            public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Null) return null;
                using var document = JsonDocument.ParseValue(ref reader);
                return (T)FromGame(document.RootElement.GetRawText(), typeof(T));
            }

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteRawValue(ToGame(value));
        }
    }
}
