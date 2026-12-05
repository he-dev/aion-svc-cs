using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Util.Quartz;
using Aion.Util.Serilog;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;

namespace Aion.Util;

public class CreateWorkflowSummary
(
    ILogger<CreateWorkflowSummary> logger,
    ForkLogging forkLogging,
    FindWorkflows findWorkflows,
    LoadWorkflow loadWorkflow
)
{
    public async Task<object> Where(WorkflowPattern workflowPattern)
    {
        // note: Uses Workflow as the type and not an object so that we can calculate next later and sort them.
        var summaries = ImmutableList<object>.Empty;

        var utcNow = DateTimeOffset.UtcNow; // note: Keeps the timestamp stable for all items.

        foreach (var workflowPath in findWorkflows.Where(workflowPattern))
        {
            var inMemoryFork = new InMemoryFork();
            using var unsubscribe = forkLogging.Into(inMemoryFork);

            if (await loadWorkflow.Config(workflowPath) is { } workflow)
            {
                var next =
                    TriggerBuilder
                        .Create()
                        .WithCronSchedule(workflow.Cron)
                        .Build()
                        .FiresAt(utcNow)
                        .Take(3)
                        .Select(x => x.ToLocalTime());

                summaries = summaries.Add(new
                {
                    name = workflow.Name,
                    isOn = workflow.Enabled,
                    cron = workflow.Cron,
                    next = next,
                    steps = workflow.Steps.Length
                });
            }
            else
            {
                var logs =
                    inMemoryFork
                        .WhereMin(LogLevel.Information)
                        .Format("{Level:u3} [{activity.event}] {Message:lj}")
                        .ToList();

                summaries = summaries.Add(new
                {
                    path = workflowPath.Relative,
                    logs = logs,
                });
            }
        }


        return new { workflows = summaries };
    }
}