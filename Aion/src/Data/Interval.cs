using System;
using System.Text.Json.Serialization;
using Aion.Util.Json;

namespace Aion.Data;

public readonly record struct Interval
(
    [property: JsonConverter(typeof(LocalDateTimeOffsetConverter))] DateTimeOffset StartsAt,
    [property: JsonConverter(typeof(LocalDateTimeOffsetConverter))] DateTimeOffset EndsAt
)
{
    [JsonIgnore]
    public TimeSpan Duration => EndsAt - StartsAt;

    [JsonIgnore]
    public bool IsValid => StartsAt != default && EndsAt != default && StartsAt <= EndsAt;
}
