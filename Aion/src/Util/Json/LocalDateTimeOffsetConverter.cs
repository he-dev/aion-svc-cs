using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aion.Util.Json;

/// <summary>Reads and writes server-local timestamps without an explicit offset.</summary>
/// <remarks>
/// Editing a date can move it into a different season. The server derives the offset
/// for the edited date so the author need not adjust it by hand.
/// </remarks>
public sealed class LocalDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var local = reader.GetDateTime();
        if (local.Kind != DateTimeKind.Unspecified)
        {
            throw new JsonException("Expected a local timestamp without a UTC offset.");
        }

        return new DateTimeOffset(local);
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToLocalTime().DateTime);
    }
}
