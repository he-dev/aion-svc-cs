using System;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core;
using Aion.Data;
using Aion.Data.JobInputs;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Apps.Daemon;

public class WorkflowDefaultJob
(
    ILogger<WorkflowDefaultJob> logger,
    LoadWorkflow loadWorkflow,
    ExecuteWorkflow executeWorkflow,
    ScheduleWorkflow scheduleWorkflow
) : IJob<WorkflowDefaultInput>
{
    public async ValueTask Execute(IJobExecutionContext context, WorkflowDefaultInput input, CancellationToken cancellationToken = default)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<WorkflowDefaultJob>(),
        [
            ActivityStory.Internal,
            ("job.key", context.JobDetail.Key),
            ("job.mode", WorkflowMode.Default),
            ("workflow.name", input.WorkflowName),
        ]);

        logger.Wired.Init.LogDebug("Execute job {job.key} - {activity.event:l}", Wired.FromScope, Wired.FromScope);

        try
        {
            if (await loadWorkflow.Config(input.WorkflowName) is { } config)
            {
                await executeWorkflow.WhenEnabled(config, cancellationToken);
                logger.Wired.Okay.LogInformation("Execute job {job.key} - {activity.event:l}: in {activity.duration_ms:N0} ms.", Wired.FromScope, Wired.FromScope, Wired.FromScope);
            }
            else
            {
                await scheduleWorkflow.Deletion(WorkflowMode.Default, input.WorkflowName, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            logger.Wired.Halt.LogError("Execute job {job.key} - {activity.event:l}: cancelled after {activity.duration_ms:N0} ms.", Wired.FromScope, Wired.FromScope, Wired.FromScope);
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.LogError(ex, "Execute job {job.key} - {activity.event:l}: crashed after {activity.duration_ms:N0} ms.", Wired.FromScope, Wired.FromScope, Wired.FromScope);
            throw new JobExecutionException(ex);
        }
    }
}
