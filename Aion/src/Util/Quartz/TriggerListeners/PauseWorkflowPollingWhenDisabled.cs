using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data.Scheduler;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Wiretap.Core;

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
        logger.Snap<PauseWorkflowPollingWhenDisabled>().LogWarning("Workflow polling is disabled. Job {trigger.key} has been paused.", context.JobDetail.Key);
        return true;
    }

    public ValueTask TriggerFired(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        logger.Snap<PauseWorkflowPollingWhenDisabled>().LogDebug("Workflow polling {trigger.key} has fired.", trigger.Key);
        return ValueTask.CompletedTask;
    }

    public ValueTask TriggerMisfired(ITrigger trigger, IScheduler scheduler, CancellationToken cancellationToken = default)
    {
        logger.Snap<PauseWorkflowPollingWhenDisabled>().LogDebug("Workflow polling {trigger.key} has misfired.", trigger.Key);
        return ValueTask.CompletedTask;
    }

    public static IReadOnlyCollection<IMatcher<TriggerKey>> Matchers { get; } = [NameMatcher<TriggerKey>.NameEquals("workflow-polling")];
}