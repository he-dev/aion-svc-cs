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
        logger.With.First.LogDebug("Starting job {job.key}.", context.JobDetail.Key);

        try
        {
            await scheduleWorkflow.AsCron<WorkflowDefaultJob>(WorkflowPattern.Any);
            logger.With.Last.LogInformation("Job {job.key} completes in {activity.duration_ms:N0} ms.");
        }
        catch (Exception ex)
        {
            logger.With.Last.LogError(ex, "Job {job.key} crashes after {activity.duration_ms:N0} ms.");
            throw new JobExecutionException(ex);
        }
    }
}