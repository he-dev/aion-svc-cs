using System;
using System.Collections.Immutable;
using System.Threading.Tasks;
using Aion.Data;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Downtimes;

public class GetDowntimes
(
    ILogger<GetDowntimes> logger,
    LockWorkflowRepository lockWorkflowRepository,
    SearchRepository searchRepository,
    LoadFile loadFile
)
{
    public async Task<IImmutableList<Downtime>> Where(WorkflowPattern workflowPattern)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<GetDowntimes>(),
        [
            ActivityStory.Baseline,
            ("workflow.pattern", workflowPattern.Value)
        ]);

        using var repositoryLock = await lockWorkflowRepository.Exclusively();
        var paths = searchRepository.ForDowntimes(workflowPattern);
        if (paths.Count == 0)
        {
            logger.Wired.Halt.LogDebug(
                "Get downtimes for {workflow.pattern} - {activity.event:l}: no matching downtimes",
                Wired.FromScope, Wired.FromScope);
            return [];
        }

        var downtimes = ImmutableList.CreateBuilder<Downtime>();
        foreach (var path in paths)
        {
            try
            {
                switch (await loadFile.FromRepository<Downtime>(path))
                {
                    case { IsValid: true } downtime:
                        downtimes.Add(downtime with { Name = path.Name });
                        break;

                    case { } downtime:
                        logger.Wired.Tick.LogError(
                            "Downtime for {workflow.name} has an invalid interval from {downtime.start} to {downtime.end}",
                            path.Name, downtime.StartsOnUtc, downtime.EndsOnUtc);
                        break;
                }
            }
            catch (Exception e)
            {
                logger.Wired.Tick.LogError(e, "Unable to retrieve downtime for {workflow.name}", path.Name);
            }
        }

        var failed = paths.Count - downtimes.Count;
        switch (failed)
        {
            case 0:
                logger.Wired.Okay.LogInformation(
                    "Get downtimes for {workflow.pattern} - {activity.event:l}: {downtime.count} downtimes",
                    Wired.FromScope, Wired.FromScope, paths.Count);
                break;

            case > 0:
                logger.Wired.Fail.LogError(
                    "Get downtimes for {workflow.pattern} - {activity.event:l}: unable to retrieve {downtime.failed} of {downtime.count} downtimes",
                    Wired.FromScope, Wired.FromScope, failed, paths.Count);
                break;
        }

        return downtimes.ToImmutable();
    }
}
