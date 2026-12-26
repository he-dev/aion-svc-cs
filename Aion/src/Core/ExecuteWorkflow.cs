using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data.Configs;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class ExecuteWorkflow
(
    ILogger<ExecuteWorkflow> logger,
    RenderWorkflow renderWorkflow,
    SubscribeWorkflowLogger subscribeWorkflowLogger,
    ExecuteStep executeStep
)
{
    public async Task WhenEnabled(WorkflowConfig workflow, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);

        using var scope = logger.BeginScopeAbout(Code<ExecuteWorkflow>.WithCaller().Kebab,
            [ActivityStory.Baseline, ("workflow.name", workflow.Name), ("workflow.mode", workflow.Mode)]);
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

        IDisposable? subscription = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var loggerConfiguration = await renderWorkflow.LoggerConfiguration(workflow);
            subscription = subscribeWorkflowLogger.WhenConfigured(loggerConfiguration);

            foreach (var step in workflow.Steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await executeStep.WhenEnabled(workflow, step, cancellationToken);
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
        finally
        {
            // Keep the subscription alive through the terminal event, including cancellation and failure.
            subscription?.Dispose();
        }
    }
}
