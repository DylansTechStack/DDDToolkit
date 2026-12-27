using System.Text.Json;
using System.Text.Json.Serialization;

namespace DTS.DDD.Storage;

/// <summary>
/// Writes a <see cref="StorageObject"/> to JSON as <c>"bucket/path"</c> and reads that text back. The attribute on
/// <see cref="StorageObject"/> selects the converter, so an application registers nothing.
/// </summary>
internal sealed class StorageObjectJsonConverter : JsonConverter<StorageObject>
{
    public override StorageObject Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.String && StorageObject.TryParse(reader.GetString(), out var value)
            ? value
            : throw new JsonException("A storage object is a JSON string with bucket/path, such as \"profile-media/tenant/seat/avatar.png\".");

    public override void Write(Utf8JsonWriter writer, StorageObject value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}
