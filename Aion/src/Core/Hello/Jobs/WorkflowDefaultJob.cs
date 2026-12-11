using System;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core.Story.Workflows;
using Aion.Data;
using Aion.Data.JobInputs;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;

namespace Aion.Core.Hello.Jobs;

public class WorkflowDefaultJob
(
    ILogger<WorkflowDefaultJob> logger,
    ExecuteWorkflow executeWorkflow
) : IJob<WorkflowDefaultInput>
{
    public async ValueTask Execute(IJobExecutionContext context, WorkflowDefaultInput input, CancellationToken cancellationToken = default)
    {
        using var about = logger.Internal.BeginScopeAbout<WorkflowDefaultJob>
        ([
            ("job.key", context.JobDetail.Key),
            ("job.type", WorkflowMode.Default),
            ("workflow.name", input.WorkflowName),
        ]);

        about.First.LogDebug(null);

        try
        {
            await executeWorkflow.Invoke(input.WorkflowName, ImmutableList<string>.Empty, cancellationToken);
            about.Last.LogInformation("Job {job.key} completes in {activity.duration_ms:N0} ms.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            about.Last.LogError("Job '{job.key}' was canceled after {activity.duration_ms:N0} ms.");
        }
        catch (OperationCanceledException)
        {
            about.Last.LogError("Job '{job.key}' canceled and deleted after {activity.duration_ms:N0} ms.");
        }
        catch (Exception ex)
        {
            about.Last.LogError(ex, "Job '{job.key}' fails after {activity.duration_ms:N0} ms.");
            throw new JobExecutionException(ex);
        }
    }
}