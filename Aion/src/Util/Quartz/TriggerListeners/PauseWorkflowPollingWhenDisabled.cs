using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data.Scheduler;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Wiretap.Data;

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
        logger.LogWarning("Trigger workflow polling - {@activity.toast:l}: disabled; job {job.key} has been paused", ActivityToast.Veto, context.JobDetail.Key);
        return true;
    }

    public ValueTask TriggerFired(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        logger.LogDebug("Trigger workflow polling - {@activity.toast:l}", ActivityToast.Okay);
        return ValueTask.CompletedTask;
    }

    public ValueTask TriggerMisfired(ITrigger trigger, IScheduler scheduler, CancellationToken cancellationToken = default)
    {
        logger.LogDebug("Trigger workflow polling - {@activity.toast:l}: misfired", ActivityToast.Fail);
        return ValueTask.CompletedTask;
    }

    public static IReadOnlyCollection<IMatcher<TriggerKey>> Matchers { get; } =
    [
        GroupMatcher<TriggerKey>.GroupEquals("default://workflows"),
        NameMatcher<TriggerKey>.NameEquals("polling")
    ];
}