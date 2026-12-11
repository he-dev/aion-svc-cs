using System;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core.Story.Workflows;
using Aion.Data;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;

namespace Aion.Core.Hello.Jobs;

internal class WorkflowPollingJob
(
    ILogger<WorkflowPollingJob> logger,
    ScheduleWorkflow scheduleWorkflow
) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var about = logger.Internal.BeginScopeAbout<WorkflowPollingJob>
        ([
            ("job.key", context.JobDetail.Key),
        ]);

        about.First.LogDebug(null);

        try
        {
            await scheduleWorkflow.AsCron<WorkflowDefaultJob>(WorkflowPattern.Any);
            about.Last.Toast("Complete").LogInformation("Job {job.key} completes in {activity.duration_ms:N0} ms.");
        }
        catch (Exception ex)
        {
            about.Last.Toast("Crashed").LogError(ex, "Job {job.key} crashes after {activity.duration_ms:N0} ms.");
            throw new JobExecutionException(ex);
        }
    }
}
