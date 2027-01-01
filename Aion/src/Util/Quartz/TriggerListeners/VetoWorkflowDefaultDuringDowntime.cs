using System;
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
    LockRepository lockRepository,
    SearchRepository searchRepository,
    LoadFile loadFile,
    DeleteFile deleteFile,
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

        using var repositoryLock = await lockRepository.Exclusively();

        Downtime? downtime = null;
        RepositoryFilePath? downtimePath = null;
        try
        {
            var input = context.GetInput<WorkflowDefaultInput>() ?? throw new InvalidOperationException($"Trigger {trigger.Key} is missing its input.");
            downtimePath = searchRepository.ForDowntime(input.WorkflowName);

            // meta: Missing downtime files are normal. File.Exists would also conceal access failures.
            _ = File.GetAttributes(downtimePath.Full);
            downtime = await loadFile.FromRepository<Downtime>(downtimePath);
            if (!downtime.When.IsValid)
            {
                logger.Wired.Tick.LogError(
                    "Downtime for {workflow.name} has an invalid interval from {downtime.start} to {downtime.end}",
                    Wired.FromScope, downtime.When.StartsAt, downtime.When.EndsAt);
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

        if (downtime is { When.IsValid: true })
        {
            cache.Set(trigger.Key, downtime, downtime.When.EndsAt);
            logger.Wired.Tick.LogDebug("Cache for {workflow.name} now contains the latest downtime", Wired.FromScope);
        }
        else
        {
            if (cache.Get<Downtime>(trigger.Key) is { } downtimeCached)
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

        var state = downtime.StateAt(DateTimeOffset.UtcNow);
        switch (state.Status)
        {
            case DowntimeStatus.Expired:
                cache.Remove(trigger.Key);
                if (downtimePath is not null)
                {
                    try
                    {
                        deleteFile.FromRepository(downtimePath);
                        logger.Wired.Tick.LogDebug("Expired downtime for {workflow.name} has been removed", Wired.FromScope);
                    }
                    catch (Exception e)
                    {
                        logger.Wired.Tick.LogError(e, "Unable to remove expired downtime for {workflow.name}", Wired.FromScope);
                    }
                }

                logger.Wired.Halt.LogInformation("Veto workflow {workflow.name} - {activity.event:l}: downtime has expired", Wired.FromScope, Wired.FromScope);
                return false;

            case DowntimeStatus.Pending:
                logger.Wired.Halt.LogWarning("Veto workflow {workflow.name} - {activity.event:l}: downtime starts in {downtime.until_start} at {downtime.start}", Wired.FromScope, Wired.FromScope, state.UntilStart, downtime.When.StartsAt);
                return false;

            case DowntimeStatus.Ongoing:
                logger.Wired.Okay.LogWarning("Veto workflow {workflow.name} - {activity.event:l}: downtime ends in {downtime.remaining} at {downtime.end}", Wired.FromScope, Wired.FromScope, state.Remaining, downtime.When.EndsAt);
                return true;

            default:
                throw new ArgumentOutOfRangeException(nameof(state.Status));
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
}
