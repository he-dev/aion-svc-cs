using System;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;
using WorkflowPattern = Aion.Data.WorkflowPattern;

namespace Aion.Apps.Daemon;

internal class WorkflowPollingJob
(
    ILogger<WorkflowPollingJob> logger,
    ScheduleWorkflow scheduleWorkflow
) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<WorkflowPollingJob>(), [ActivityStory.Internal, ("job.key", context.JobDetail.Key),]);
        logger.Wired.Init.LogDebug("Execute job {job.key} - {activity.event:l}", Wired.FromScope, Wired.FromScope);

        try
        {
            await scheduleWorkflow.Default<WorkflowDefaultJob>(WorkflowPattern.Any);
            logger.Wired.Okay.LogInformation("Execute job {job.key} - {activity.event:l}: in {activity.duration_ms:N0} ms.", Wired.FromScope, Wired.FromScope, Wired.FromScope);
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.LogError(ex, "Execute job {job.key} - {activity.event:l}: crashed after {activity.duration_ms:N0} ms.", Wired.FromScope, Wired.FromScope, Wired.FromScope);
            throw new JobExecutionException(ex);
        }
    }
}