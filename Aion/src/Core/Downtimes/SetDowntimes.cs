using System;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Util.Serilog;
using Microsoft.Extensions.Logging;
using Serilog.Events;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Util;
using Wiretap.Util;

namespace Aion.Core.Downtimes;

public class SetDowntimes
(
    ILogger<SetDowntimes> logger,
    ObservableSink observableSink,
    LockWorkflowRepository lockWorkflowRepository,
    SearchRepository searchRepository,
    SaveFile saveFile
)
{
    public async Task Where(WorkflowPattern workflowPattern, Downtime downtime)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<SetDowntimes>(),
        [
            ActivityStory.Baseline,
            ("workflow.pattern", workflowPattern.Value)
        ]);

        using var repositoryLock = await lockWorkflowRepository.Exclusively();
        var workflows = searchRepository.ForWorkflows(workflowPattern);

        if (workflows.Count == 0)
        {
            logger.Wired.Halt.LogWarning("Set downtimes for {workflow.pattern} - {activity.event:l}: no matching workflows", Wired.FromScope, Wired.FromScope);
            return;
        }

        var subscription =
            observableSink
                .ForCurrentTrace()
                .Where(e => e.LoggerIs<SetDowntimes>() && e.Level >= LogEventLevel.Error)
                .SubscribeBuffer(out var errors);

        using (subscription)
        {
            foreach (var workflowPath in workflows)
            {
                try
                {
                    var downtimePath = searchRepository.ForDowntime(workflowPath.Name);
                    await saveFile.ToRepository(downtimePath, downtime);

                    logger.Wired.Tick.LogInformation(
                        "Downtime for {workflow.name} starts at {downtime.start} and ends at {downtime.end}",
                        workflowPath.Name, downtime.StartsOnUtc.ToLocalTime(), downtime.EndsOnUtc.ToLocalTime());
                }
                catch (Exception e)
                {
                    logger.Wired.Tick.LogError(e, "Unable to set downtime for {workflow.name}", workflowPath.Name);
                }
            }
        }

        if (errors.Count == 0)
        {
            logger.Wired.Okay.LogInformation(
                "Set downtimes for {workflow.pattern} - {activity.event:l}: {workflow.count} workflow(s)",
                Wired.FromScope, Wired.FromScope, workflows.Count);
        }
        else
        {
            logger.Wired.Fail.LogError(
                "Set downtimes for {workflow.pattern} - {activity.event:l}: {workflow.failed} of {workflow.count} workflows failed",
                Wired.FromScope, Wired.FromScope, errors.Count, workflows.Count);
        }
    }
}
