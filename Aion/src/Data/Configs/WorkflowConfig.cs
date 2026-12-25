using System;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Aion.Util.Json;

namespace Aion.Data.Configs;

public record WorkflowConfig
{
    [JsonIgnore]
    public string Name { get; init; } = null!;

    [JsonIgnore]
    public WorkflowMode Mode { get; init; } = WorkflowMode.Default;

    public bool Enabled { get; init; }

    public string Cron { get; init; } = null!;

    public ImmutableDictionary<string, JsonValue> Variables
    {
        get => field ?? ImmutableDictionary<string, JsonValue>.Empty;
        init;
    }

    /// <summary>Holds the logger reference before rendering and the resolved Serilog configuration afterwards.</summary>
    public JsonNode? Logger { get; init; }

    [JsonConverter(typeof(ImmutableArrayOrEmptyConverter<StepConfig>))]
    public ImmutableArray<StepConfig> Steps { get; init; } = [];
}

public record StepConfig
{
    public string? Name { get; init; }

    public int Index { get; init; }

    public bool Enabled { get; init; }

    public string FileName { get; init; } = null!;

    [JsonConverter(typeof(ImmutableArrayOrEmptyConverter<string>))]
    public ImmutableArray<string> Arguments { get; init; } = [];

    public ImmutableDictionary<string, string> Environment { get; init; } = ImmutableDictionary<string, string>.Empty;

    public string? WorkingDirectory { get; init; }

    public TimeSpan Timeout { get; init; } = System.Threading.Timeout.InfiniteTimeSpan;
}
