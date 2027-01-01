using System;
using System.Text.Json.Serialization;

namespace Aion.Data;

public sealed record Downtime
{
    public const string FileExtension = ".down";

    // note: The file's location identifies the workflow even if it has been renamed.
    [JsonIgnore]
    public string Name { get; init; } = null!;

    public string MatchedBy { get; init; } = null!;

    [JsonPropertyName("Downtime")]
    public Interval When { get; init; }

    public static Downtime At(string matchedBy, DateTimeOffset startsAt, DateTimeOffset endsAt)
    {
        if (startsAt > endsAt) throw new DowntimeEndsBeforeItStarts();

        return new Downtime
        {
            MatchedBy = matchedBy,
            When = new Interval(startsAt.ToLocalTime(), endsAt.ToLocalTime())
        };
    }

    public static Downtime In(string matchedBy, TimeSpan wait, TimeSpan length)
    {
        var startsAt = DateTimeOffset.UtcNow + wait;
        return At(matchedBy, startsAt, startsAt + length);
    }
}

public class DowntimeWithoutStart()
    : DataException("A downtime must specify either a start time or a wait time.");

public class DowntimeWithoutEnd()
    : DataException("A downtime must specify either an end time or a duration.");

public class DowntimeEndsBeforeItStarts()
    : DataException("A downtime must not start after it ends.");

public class DowntimeDoesNotEndInTheFuture()
    : DataException("A downtime must end in the future.");
