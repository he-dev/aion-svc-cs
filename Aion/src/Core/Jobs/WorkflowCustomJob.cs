using System;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.JobInputs;
using Aion.Util.Workflows;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Jobs;

public class WorkflowCustomJob
(
    ILogger<WorkflowCustomJob> logger,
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

        logger.Wired.Init.LogDebug("Execute job {job.key} - {activity.event:l}", Wired.FromScope, Wired.FromScope);

        try
        {
            await executeWorkflow.Invoke(input.WorkflowName, input.WorkflowSteps, cancellationToken);
            logger.Wired.Okay.LogInformation("Execute job {job.key} - {activity.event:l}: in {activity.duration_ms:N0} ms.", Wired.FromScope, Wired.FromScope, Wired.FromScope);
        }
        catch (OperationCanceledException)
        {
            logger.Wired.Halt.LogError("Execute job {job.key} - {activity.event:l}: cancelled after {activity.duration_ms:N0} ms.", Wired.FromScope, Wired.FromScope, Wired.FromScope);
        }
        catch (Exception ex)
        {
            // note: This should never happen.
            logger.Wired.Fail.LogError(ex, "Execute job {job.key} - {activity.event:l}: crashed after {activity.duration_ms:N0} ms.", Wired.FromScope, Wired.FromScope, Wired.FromScope);
            throw new JobExecutionException(ex);
        }
    }
}