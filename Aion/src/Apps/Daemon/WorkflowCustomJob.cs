using System;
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

public class WorkflowCustomJob
(
    ILogger<WorkflowCustomJob> logger,
    LoadWorkflow loadWorkflow,
    ConfigureWorkflow configureWorkflow,
    ExecuteWorkflow executeWorkflow
) : IJob<WorkflowCustomInput>
{
    public async ValueTask Execute(IJobExecutionContext context, WorkflowCustomInput input, CancellationToken cancellationToken = default)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<WorkflowCustomJob>(),
        [
            ActivityStory.Internal,
            ("job.key", context.JobDetail.Key),
            ("job.mode", WorkflowMode.Custom),
            ("workflow.name", input.WorkflowName),
        ]);

        logger.Wired.Init.LogDebug("Execute job {job.key} - {activity.event:l}", Wired.FromScope, Wired.FromScope);

        try
        {
            if (await loadWorkflow.Config(input.WorkflowName) is { } config)
            {
                config = configureWorkflow.WithSteps(config, input.WorkflowSteps);
                await executeWorkflow.WhenEnabled(config, cancellationToken);
                logger.Wired.Okay.LogInformation("Execute job {job.key} - {activity.event:l}: in {activity.duration_ms:N0} ms.", Wired.FromScope, Wired.FromScope, Wired.FromScope);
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