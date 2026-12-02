using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data.Specs;
using Aion.Util;
using Aion.Util.Scriban;
using Aion.Util.Wiretap;
using Microsoft.Extensions.Logging;
using Wiretap.Core;

namespace Aion.Core.Magic.Workflows;

public class ExecuteStep
(
    ILogger<ExecuteStep> logger,
    IStartProcess startProcess
)
{
    public async Task AsProcess
    (
        StepSpec step,
        IImmutableList<TemplateVariable> templateVariables,
        CancellationToken cancellationToken = default
    )
    {
        using var about = logger.Baseline.BeginScopeAbout<ExecuteStep>
        ([
            ("workflow.step.index", step.Index),
            ("workflow.step.name", step.Name),
        ]);
        about.Zero.LogInformation("Workflow[{workflow.name:l}].Step[{workflow.step.index:l}] executing...");


        if (!step.Enabled)
        {
            about.Last.With(Outro.Disabled).LogInformation("Workflow[{workflow.name:l}].Step[{workflow.step.index:l}] is disabled.");
            return;
        }

        templateVariables =
            templateVariables
                .Add(TemplateVariable.Trace("Id", Activity.Current?.TraceId.ToString()))
                .Add(TemplateVariable.Trace("SpanId", Activity.Current?.SpanId.ToString()));

        try
        {
            // core: Throwing it inside the try/catch so that it can be logged here.
            cancellationToken.ThrowIfCancellationRequested();

            // core: Set the timeout for the process.
            using var timeoutCts = new CancellationTokenSource(step.Timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);

            // note: Template variable renderings are small and fast. It does not matter that they are inside the timeout.
            try
            {
                if (await startProcess.Invoke(step.ToStartInfo(templateVariables), linkedCts.Token))
                {
                    about.Last.With(Outro.Complete).LogInformation("Workflow[{workflow.name:l}].Step[{workflow.step.index:l}] completes in {activity.duration_ms:l} ms.");
                }
                else
                {
                    about.Last.With(Outro.Failed).LogError("Workflow[{workflow.name:l}].Step[{workflow.step.index:l}] fails after {activity.duration_ms:l} ms.");
                }
            }
            // core: Allow the workflow to continue only when the step timed out.
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                about.Last.With(Outro.TimedOut).LogError("Workflow[{workflow.name:l}].Step[{workflow.step.index:l}] times out after {activity.duration_ms:l} ms.");
            }
        }
        catch (OperationCanceledException)
        {
            about.Last.With(Outro.Cancelled).LogError("Workflow[{workflow.name:l}].Step[{workflow.step.index:l}] has been cancelled after {activity.duration_ms:l} ms.");

            // core: Let the workflow handle the cancellation.
            throw;
        }
        catch (Exception ex)
        {
            about.Last.With(Outro.Crashed).LogError(ex, "Workflow[{workflow.name:l}].Step[{workflow.step.index:l}] crashes after {activity.duration_ms:l} ms with an exception.");
        }
    }

    public static class Outro
    {
        public static ActivityOutro Complete { get; } = new(nameof(Complete));
        public static ActivityOutro Disabled { get; } = new(nameof(Disabled));
        public static ActivityOutro Cancelled { get; } = new(nameof(Cancelled));
        public static ActivityOutro TimedOut { get; } = new(nameof(TimedOut));
        public static ActivityOutro Failed { get; } = new(nameof(Failed));
        public static ActivityOutro Crashed { get; } = new(nameof(Crashed));
    }
}