using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dilo.Core.Storage;

/// <summary>
/// Choices are saved by name ("TopRight"). A name this version doesn't know, from a newer Dilo or a hand edit, reads
/// as the first choice instead of throwing the whole settings file away.
/// </summary>
public sealed class LenientEnums : JsonConverterFactory
{
    public override bool CanConvert(Type type) => type.IsEnum;

    public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(One<>).MakeGenericType(type))!;

    private sealed class One<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String) return Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var named) && Enum.IsDefined(named) ? named : default;
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var n)) return Enum.IsDefined(typeof(T), n) ? (T)Enum.ToObject(typeof(T), n) : default;
            reader.Skip();
            return default;
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}
