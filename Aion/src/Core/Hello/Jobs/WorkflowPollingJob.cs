using System;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core.Story.Workflows;
using Aion.Data;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Hello.Jobs;

internal class WorkflowPollingJob
(
    ILogger<WorkflowPollingJob> logger,
    ScheduleWorkflow scheduleWorkflow
) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal, ("job.key", context.JobDetail.Key),]);
        logger.With.First.LogDebug("Execute job {job.key} - {@activity.toast:l}", context.JobDetail.Key, ActivityToast.Next);

        try
        {
            await scheduleWorkflow.Default<WorkflowDefaultJob>(WorkflowPattern.Any);
            logger.With.Last.LogInformation("Execute job {job.key} - {@activity.toast:l}: in {activity.duration_ms:N0} ms.", context.JobDetail.Key, ActivityToast.Okay, scope.ElapsedMs);
        }
        catch (Exception ex)
        {
            logger.With.Last.LogError(ex, "Execute job {job.key} - {@activity.toast:l}: crashed after {activity.duration_ms:N0} ms.", context.JobDetail.Key, ActivityToast.Fail, scope.ElapsedMs);
            throw new JobExecutionException(ex);
        }
    }
}