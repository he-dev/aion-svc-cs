using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reactive.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Aion.Data;
using Aion.Util.Quartz;
using Microsoft.Extensions.Logging;
using Quartz;
using Serilog.Events;
using Wiretap.Core;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;
using Wiretap.Extensions.Serilog.Util;

namespace Aion.Core;

public class GetWorkflowDiagnostics
(
    ILogger<GetWorkflowDiagnostics> logger,
    ObservableSink observableSink,
    SearchRepository searchRepository,
    LoadWorkflow loadWorkflow,
    ISchedulerFactory schedulerFactory
)
{
    public async IAsyncEnumerable<WorkflowDiagnostics> Where
    (
        FilePattern filePattern,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        var utcNow = DateTimeOffset.UtcNow; // note: Keeps the timestamp stable for all items.

        var groupMatcher = GroupMatcher<JobKey>.GroupEquals($"{WorkflowMode.Default}://workflows".ToLowerInvariant());

        var scheduler = await schedulerFactory.GetScheduler(cancellationToken);
        var jobKeys = await scheduler.GetJobKeys(groupMatcher, cancellationToken);

        foreach (var workflowPath in searchRepository.ForWorkflows(filePattern))
        {
            var logEvents = new LogEventBuffer();
            using var unsubscribe = observableSink.ForCurrentTrace().Where(e => e.Level >= LogEventLevel.Information).Subscribe(logEvents);
            using var scope = logger.BeginScopeWith(("workflow.name", workflowPath.Name));

            if (await loadWorkflow.Config(workflowPath) is { } workflow)
            {
                var logs =
                    logEvents
                        .Format("{Level:u3} [{activity.event}] {Message:j}")
                        .ToImmutableList();

                var jobKey = jobKeys.SingleOrDefault(x => x.Name.Equals(workflowPath.Name, StringComparison.InvariantCultureIgnoreCase));
                var triggers = jobKey is not null ? await scheduler.GetTriggersOfJob(jobKey, cancellationToken) : [];

                var next =
                    triggers
                        .SelectMany(t => t.FiresAt(utcNow).Take(3)).Select(n => n.ToLocalTime())
                        .ToImmutableList();

                if (next is { Count: 0 })
                {
                    next =
                        TriggerBuilder
                            .Create()
                            .WithCronSchedule(workflow.Cron)
                            .Build()
                            .FiresAt(utcNow)
                            .Take(3)
                            .Select(x => x.ToLocalTime())
                            .ToImmutableList();
                }


                yield return new WorkflowDiagnostics
                (
                    Name: workflow.Name,
                    Enabled: workflow.Enabled,
                    Cron: workflow.Cron,
                    Next: next,
                    Steps: workflow.Steps.Length,
                    JobKey: jobKey,
                    TriggerKeys: triggers?.Select(t => t.Key).ToImmutableList(),
                    Logs: logs
                );
            }
            else
            {
                var logs =
                    logEvents
                        .Where(e => e.Level >= LogEventLevel.Error)
                        .Format("{Level:u3} [{activity.event}] {Message:lj}")
                        .ToImmutableList();

                yield return new WorkflowDiagnostics
                (
                    Name: workflowPath.Name,
                    Enabled: null,
                    Cron: null,
                    Next: null,
                    Steps: null,
                    JobKey: null,
                    TriggerKeys: null,
                    Logs: logs
                );
            }
        }
    }
}
