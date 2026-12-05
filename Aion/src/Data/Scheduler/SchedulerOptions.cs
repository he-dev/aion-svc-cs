using System;
using System.Text.Json.Serialization;

namespace Aion.Data.Scheduler;

public record SchedulerOptions
{
    public WorkflowPolling Polling { get; init; } = new();

    public TimeSpan StartDelay { get; init; }

    public Repository Repository { get; set; } = null!;
}

public record WorkflowPolling
{
    public string Cron { get; init; } = null!;
    public bool Enabled { get; init; } = true;
}

public record Repository
{
    public string Path { get; init; }

    [JsonIgnore]
    public string Name => System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path));
}