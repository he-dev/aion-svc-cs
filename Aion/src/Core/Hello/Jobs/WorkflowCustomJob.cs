using System;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core.Story.Workflows;
using Aion.Data;
using Aion.Data.JobInputs;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Hello.Jobs;

public class WorkflowCustomJob
(
    ILogger<WorkflowDefaultJob> logger,
    ExecuteWorkflow executeWorkflow
) : IJob<WorkflowCustomInput>
{
    public async ValueTask Execute(IJobExecutionContext context, WorkflowCustomInput input, CancellationToken cancellationToken = default)
    {
        using var scope = logger.BeginScopeAboutCaller
        ([
            ActivityStory.Internal,
            ("job.key", context.JobDetail.Key),
            ("job.type", WorkflowMode.Custom),
            ("workflow.name", input.WorkflowName),
        ]);

        logger.With.First.LogDebug("Job {job.key} is executing.");

        try
        {
            await executeWorkflow.Invoke(input.WorkflowName, input.WorkflowSteps, cancellationToken);
            logger.With.Last.LogInformation("Job {job.key} completes in {activity.duration_ms:N0} ms.");
        }
        catch (OperationCanceledException)
        {
            logger.With.Last.LogError("Job {job.key} was canceled after {activity.duration_ms:N0} ms.");
        }
        catch (Exception ex)
        {
            // note: This should never happen.
            logger.With.Last.LogError(ex, "Job {job.key} crashes after {activity.duration_ms:N0} ms.");
            throw new JobExecutionException(ex);
        }
    }
}