using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data.Scheduler;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Util.Quartz.TriggerListeners;

public class PauseWorkflowPollingWhenDisabled
(
    ILogger<PauseWorkflowPollingWhenDisabled> logger,
    IOptions<SchedulerOptions> schedulerOptions
) : ITriggerListener
{
    public async ValueTask<bool> VetoJobExecution(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = new())
    {
        if (schedulerOptions.Value.Polling.Enabled)
        {
            return false;
        }

        await context.Scheduler.PauseJob(context.JobDetail.Key, cancellationToken);
        logger.Wired.Veto.LogWarning("Trigger workflow polling - {activity.event:l}: disabled; Job {job.key} has been paused", Wired.FromScope, context.JobDetail.Key);
        return true;
    }

    public ValueTask TriggerFired(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        logger.Wired.Okay.LogDebug("Trigger workflow polling - {activity.event:l}", Wired.FromScope);
        return ValueTask.CompletedTask;
    }

    public ValueTask TriggerMisfired(ITrigger trigger, IScheduler scheduler, CancellationToken cancellationToken = default)
    {
        logger.Wired.Fail.LogDebug("Trigger workflow polling - {activity.event:l}: misfired", Wired.FromScope);
        return ValueTask.CompletedTask;
    }

    public static IReadOnlyCollection<IMatcher<TriggerKey>> Matchers { get; } =
    [
        GroupMatcher<TriggerKey>.GroupEquals("default://workflows"),
        NameMatcher<TriggerKey>.NameEquals("polling")
    ];
}