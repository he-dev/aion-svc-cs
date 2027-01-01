using System;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aion.Util.Json;

/// <summary>Treats an explicit null like an omitted collection in workflow configuration.</summary>
/// <remarks>
/// An omitted property retains its initializer. Unlike immutable dictionaries, immutable arrays
/// are value types, so an explicit null would cause deserialization to fail before the property
/// could handle it. The converter reads null as an empty array to give both forms the same result.
/// </remarks>
public sealed class ImmutableArrayOrEmptyConverter<T> : JsonConverter<ImmutableArray<T>>
{
    public override ImmutableArray<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType == JsonTokenType.Null ? [] : JsonSerializer.Deserialize<ImmutableArray<T>>(ref reader, options);
    }

    public override void Write(Utf8JsonWriter writer, ImmutableArray<T> value, JsonSerializerOptions options)
    {
        JsonSerializer.Serialize(writer, value, options);
    }
}
