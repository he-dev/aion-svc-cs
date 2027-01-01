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

    /// <summary>Specifies the optional template for the supplementary logger's name.</summary>
    public string? Logger { get; init; }

    // note: An explicit null would cause deserialization to fail because ImmutableArray is a value type.
    [JsonConverter(typeof(ImmutableArrayOrEmptyConverter<StepConfig>))]
    public ImmutableArray<StepConfig> Steps { get; init; } = [];
}

public record StepConfig
{
    public string Name { get; init; } = null!;

    [JsonIgnore]
    public int Index { get; init; }

    public bool Enabled { get; init; }

    public string FileName { get; init; } = null!;

    [JsonConverter(typeof(ImmutableArrayOrEmptyConverter<string>))]
    public ImmutableArray<string> Arguments { get; init; } = [];

    public ImmutableDictionary<string, string> Environment
    {
        get => field ?? ImmutableDictionary<string, string>.Empty;
        init;
    }

    public string? WorkingDirectory { get; init; }

    public TimeSpan Timeout { get; init; } = System.Threading.Timeout.InfiniteTimeSpan;
}