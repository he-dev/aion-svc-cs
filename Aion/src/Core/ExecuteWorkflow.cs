using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class ExecuteWorkflow
(
    ILogger<ExecuteWorkflow> logger,
    IOptions<SchedulerOptions> schedulerOptions,
    SubscribeWorkflowLogger subscribeWorkflowLogger,
    ExecuteStep executeStep
)
{
    public async Task WhenEnabled(WorkflowConfig workflow, WorkflowMode workflowMode, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);

        using var scope = logger.BeginScopeAbout(Code<ExecuteWorkflow>.WithCaller().Kebab, ActivityStory.Baseline, ("workflow.name", workflow.Name));
        logger.Wired.Init.LogDebug("{activity.about:l}: {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope, Wired.FromScope);

        if (!workflow.Enabled)
        {
            logger.Wired.Veto.LogError("Execute workflow {workflow.name} - {activity.event:l}: disabled.", Wired.FromScope, Wired.FromScope);
            return;
        }

        if (!workflow.Steps.Any(s => s.Enabled))
        {
            logger.Wired.Veto.LogError("Execute workflow {workflow.name} - {activity.event:l}: no steps to execute.", Wired.FromScope, Wired.FromScope);
            return;
        }

        var renderWorkflowProperty = new RenderWorkflowProperty(workflow.Variables)
        {
            TraceId = Activity.Current!.TraceId.ToHexString(),
            RepositoryHome = schedulerOptions.Value.Repository.Path,
            RepositoryName = schedulerOptions.Value.Repository.Name,
            WorkflowName = workflow.Name,
            WorkflowMode = workflowMode
        };

        // core: The subscription must outlive both catch blocks to record cancellation and failure.
        using var workflowLoggerSubscription = await subscribeWorkflowLogger.WhenConfigured(workflow.Logger, renderWorkflowProperty);

        try
        {
            foreach (var step in workflow.Steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await executeStep.AsProcess(step, renderWorkflowProperty, cancellationToken);
            }

            logger.Wired.Okay.LogInformation
            (
                "Execute workflow {workflow.name} - {activity.event:l}: in {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope
            );
        }
        catch (OperationCanceledException)
        {
            logger.Wired.Halt.LogInformation
            (
                "Execute workflow {workflow.name} - {activity.event:l}: cancellation after {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope
            );
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.LogInformation
            (
                ex, "Execute workflow {workflow.name} - {activity.event:l}: unknown exception after {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope
            );
        }
    }
}
