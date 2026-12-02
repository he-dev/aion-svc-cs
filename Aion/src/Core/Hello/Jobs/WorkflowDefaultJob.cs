using System;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core.Magic.Workflows;
using Aion.Data;
using Aion.Data.JobInputs;
using Aion.Util;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;

namespace Aion.Core.Hello.Jobs;

public class WorkflowDefaultJob
(
    ILogger<WorkflowDefaultJob> logger,
    LoadWorkflow loadWorkflow,
    ExecuteWorkflow executeWorkflow,
    ScheduleWorkflow scheduleWorkflow
) : IJob<WorkflowRegularInput>
{
    public async ValueTask Execute(IJobExecutionContext context, WorkflowRegularInput input, CancellationToken cancellationToken = default)
    {
        using var about = logger.Internal.BeginScopeAbout<WorkflowDefaultJob>
        ([
            ("job.key", context.JobDetail.Key),
            ("job.type", WorkflowMode.Default),
            ("workflow.name", input.WorkflowName),
        ]);

        about.Zero.LogDebug(null);

        try
        {
            if (await loadWorkflow.Spec(input.WorkflowName) is { } workflow)
            {
                await executeWorkflow.Invoke(workflow, ImmutableList<string>.Empty, cancellationToken);
                about.Last.LogInformation("Job '{job.key}' completes in {activity.duration_ms:N0} ms.");
            }
            else
            {
                await scheduleWorkflow.Deletion(context.Trigger);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            about.Last.LogError("Job '{job.key}' was canceled after {activity.duration_ms:N0} ms.");
        }
        catch (OperationCanceledException)
        {
            await scheduleWorkflow.Deletion(context.Trigger);
            about.Last.LogError("Job '{job.key}' canceled and deleted after {activity.duration_ms:N0} ms.");
        }
        catch (Exception ex)
        {
            about.Last.LogError(ex, "Job '{job.key}' fails after {activity.duration_ms:N0} ms.");
            throw new JobExecutionException(ex);
        }
    }
}