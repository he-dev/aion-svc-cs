using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using YamlDotNet.Serialization;

namespace Aion.Data.Configs;

// note: This class is deserialized from JSON, or YAML.
public record WorkflowConfig
{
    [YamlIgnore]
    [JsonIgnore]
    public string Name { get; init; } = null!;

    public bool Enabled { get; init; }

    public string Cron { get; init; } = null!;

    public Dictionary<string, string> Variables { get; init; } = new();

    public string? Logger { get; init; }

    public List<StepConfig> Steps { get; init; } = [];
}

public record StepConfig
{
    public string? Name { get; init; }

    public int Index { get; init; }

    public bool Enabled { get; init; }

    public string FileName { get; init; } = null!;

    public List<string> Arguments { get; init; } = [];

    public Dictionary<string, string> Environment { get; init; } = new();

    public string? WorkingDirectory { get; init; }

    public TimeSpan Timeout { get; init; } = System.Threading.Timeout.InfiniteTimeSpan;
}