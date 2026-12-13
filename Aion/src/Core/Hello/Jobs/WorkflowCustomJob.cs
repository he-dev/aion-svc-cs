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
            ("workflow.mode", WorkflowMode.Custom),
            ("workflow.name", input.WorkflowName),
        ]);

        logger.With.First.LogDebug("Execute job {job.key} - {@activity.toast:l}", context.JobDetail.Key, ActivityToast.Next);

        try
        {
            await executeWorkflow.Invoke(input.WorkflowName, input.WorkflowSteps, cancellationToken);
            logger.With.Last.LogInformation("Execute job {job.key} - {@activity.toast:l}: in {activity.duration_ms:N0} ms.", context.JobDetail.Key, ActivityToast.Okay, scope.ElapsedMs);
        }
        catch (OperationCanceledException)
        {
            logger.With.Last.LogError("Execute job {job.key} - {@activity.toast:l}: cancelled after {activity.duration_ms:N0} ms.", context.JobDetail.Key, ActivityToast.Veto, scope.ElapsedMs);
        }
        catch (Exception ex)
        {
            // note: This should never happen.
            logger.With.Last.LogError(ex, "Execute job {job.key} - {@activity.toast:l}: crashed after {activity.duration_ms:N0} ms.", context.JobDetail.Key, ActivityToast.Fail, scope.ElapsedMs);
            throw new JobExecutionException(ex);
        }
    }
}