using System;
using System.Collections.Immutable;
using Quartz;

namespace Aion.Data;

public record WorkflowDiagnostics
(
    string Name,
    bool? Enabled,
    string? Cron,
    int? Steps,
    JobKey? JobKey,
    IImmutableList<TriggerKey>? TriggerKeys,
    IImmutableList<DateTimeOffset>? Next,
    IImmutableList<string> Logs
);