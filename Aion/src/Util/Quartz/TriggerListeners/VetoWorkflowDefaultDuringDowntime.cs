using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core;
using Aion.Data;
using Aion.Data.JobInputs;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Util.Quartz.TriggerListeners;

public class VetoWorkflowDefaultDuringDowntime
(
    ILogger<VetoWorkflowDefaultDuringDowntime> logger,
    LockWorkflowRepository lockWorkflowRepository,
    SearchRepository searchRepository,
    LoadFile loadFile,
    IMemoryCache cache
) : ITriggerListener
{
    public async ValueTask<bool> VetoJobExecution(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<VetoWorkflowDefaultDuringDowntime>(),
        [
            ActivityStory.Internal,
            ("workflow.name", trigger.Key.Name)
        ]);

        using var repositoryLock = await lockWorkflowRepository.Exclusively();

        WorkflowDowntime? downtime = null;
        RepositoryFilePath? downtimePath = null;
        try
        {
            var input = context.GetInput<WorkflowDefaultInput>() ?? throw new InvalidOperationException($"Trigger {trigger.Key} is missing its input.");
            downtimePath = searchRepository.ForDowntime(input.WorkflowName);

            // meta: Missing locks are normal. File.Exists would also conceal access failures.
            _ = File.GetAttributes(downtimePath.Full);
            downtime = await loadFile.FromRepository<WorkflowDowntime>(downtimePath);
            if (!downtime.IsValid)
            {
                logger.Wired.Tick.LogError(
                    "Downtime for {workflow.name} has an invalid interval from {downtime.start} to {downtime.end}",
                    Wired.FromScope, downtime.StartsOnUtc, downtime.EndsOnUtc);
            }
        }
        catch (FileNotFoundException)
        {
            cache.Remove(trigger.Key);
            logger.Wired.Halt.LogDebug("Veto workflow {workflow.name} - {activity.event:l}: no downtime", Wired.FromScope, Wired.FromScope);
            return false;
        }
        catch (Exception e)
        {
            logger.Wired.Tick.LogError(e, "Downtime for {workflow.name} is unreadable", Wired.FromScope);
        }

        if (downtime is { IsValid: true })
        {
            cache.Set(trigger.Key, downtime, downtime.EndsOnUtc);
            logger.Wired.Tick.LogDebug("Cache for {workflow.name} now contains the latest downtime", Wired.FromScope);
        }
        else
        {
            if (cache.Get<WorkflowDowntime>(trigger.Key) is { } downtimeCached)
            {
                logger.Wired.Tick.LogError("Downtime for {workflow.name} comes from the cache", Wired.FromScope);
                downtime = downtimeCached;
                downtimePath = null;
            }
            else
            {
                logger.Wired.Halt.LogError("Veto workflow {workflow.name} - {activity.event:l}: no cached downtime", Wired.FromScope, Wired.FromScope);
                return false;
            }
        }

        switch (downtime.Status)
        {
            case WorkflowDowntimeStatus.Expired:
                cache.Remove(trigger.Key);
                if (downtimePath is not null)
                {
                    try
                    {
                        File.Delete(downtimePath.Full);
                        logger.Wired.Tick.LogDebug("Expired downtime for {workflow.name} has been removed", Wired.FromScope);
                    }
                    catch (Exception e)
                    {
                        logger.Wired.Tick.LogError(e, "Unable to remove expired downtime for {workflow.name}", Wired.FromScope);
                    }
                }

                logger.Wired.Halt.LogInformation("Veto workflow {workflow.name} - {activity.event:l}: downtime has expired", Wired.FromScope, Wired.FromScope);
                return false;

            case WorkflowDowntimeStatus.Pending:
                logger.Wired.Halt.LogWarning("Veto workflow {workflow.name} - {activity.event:l}: downtime starts in {downtime.until_start} at {downtime.start}", Wired.FromScope, Wired.FromScope, downtime.UntilStart, downtime.StartsOnUtc.ToLocalTime());
                return false;

            case WorkflowDowntimeStatus.Ongoing:
                logger.Wired.Okay.LogWarning("Veto workflow {workflow.name} - {activity.event:l}: downtime ends in {downtime.remaining} at {downtime.end}", Wired.FromScope, Wired.FromScope, downtime.Remaining, downtime.EndsOnUtc.ToLocalTime());
                return true;

            default:
                throw new ArgumentOutOfRangeException(nameof(downtime.Status));
        }
    }

    public ValueTask TriggerFired(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        logger.Wired.Okay.LogDebug("Trigger workflow {workflow.name} - {activity.event:l}", trigger.Key.Name, Wired.FromScope);
        return ValueTask.CompletedTask;
    }

    public ValueTask TriggerMisfired(ITrigger trigger, IScheduler scheduler, CancellationToken cancellationToken = default)
    {
        logger.Wired.Fail.LogWarning("Trigger workflow {workflow.name} - {activity.event:l}: misfired", trigger.Key.Name, Wired.FromScope);
        return ValueTask.CompletedTask;
    }

    public static IReadOnlyCollection<IMatcher<TriggerKey>> Matchers { get; } =
    [
        GroupMatcher<TriggerKey>.GroupEquals("default://workflows")
    ];
}
