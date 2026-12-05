using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data.Configs;
using Aion.Util;
using Aion.Util.Dotnet;
using Aion.Util.Scriban;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;

namespace Aion.Core.Story.Workflows;

public class ExecuteStep
(
    ILogger<ExecuteStep> logger,
    StartProcess startProcess
)
{
    /// <summary>
    /// Executes a step as a process.
    /// </summary>
    /// <remarks>
    /// Logs <c>activity.toast</c>.
    /// </remarks>
    /// <param name="step"></param>
    /// <param name="templateVariables"></param>
    /// <param name="cancellationToken"></param>
    public async Task AsProcess
    (
        StepConfig step,
        IImmutableList<TemplateVariable> templateVariables,
        CancellationToken cancellationToken = default
    )
    {
        using var about = logger.Baseline.BeginScopeAbout<ExecuteStep>
        ([
            ("workflow.step.index", step.Index),
            ("workflow.step.name", step.Name),
        ]);
        about.Zero.LogInformation("Workflow {workflow.name} step {workflow.step.index} ({workflow.step.name:l}) is executing...");

        if (!step.Enabled)
        {
            about.Last.With(Toast.StepIsDisabled).LogInformation("Workflow {workflow.name} step {workflow.step.index} ({workflow.step.name:l}) is disabled.");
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
                var scriptObject =
                    templateVariables
                        .Add(TemplateVariable.Step("Index", step.Index))
                        .Add(TemplateVariable.Step("Name", step.Name))
                        .ToScriptObject();

                var arguments = step.Arguments.Select(arg => RenderTemplate.String(arg, scriptObject).Trim()).ToList();
                var processInfo = new ProcessStartInfo
                {
                    FileName = RenderTemplate.String(step.FileName, scriptObject),
                    Arguments = arguments.Join(" ").Trim(),
                    WorkingDirectory = step.WorkingDirectory,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };

                about.Tick.With(Toast.StepCommandLine).LogDebug("Starting {workflow.step.file_name} with {workflow.step.arguments}", processInfo.FileName, arguments);

                foreach (var (name, value) in step.Environment.ToDictionary(x => x.Key, x => RenderTemplate.String(x.Value, scriptObject)))
                {
                    processInfo.Environment[name] = value;
                }

                if (await startProcess.Invoke(processInfo, linkedCts.Token))
                {
                    about.Last.With(Toast.StepComplete).LogInformation("Workflow {workflow.name} step {workflow.step.index} ({workflow.step.name:l}) completes in {activity.duration_ms:N0} ms.");
                }
                else
                {
                    about.Last.With(Toast.StepFailed).LogError("Workflow {workflow.name} step {workflow.step.index} ({workflow.step.name}) fails after {activity.duration_ms:N0} ms.");
                }
            }
            // core: Allow the workflow to continue only when the step timed out.
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                about.Last.With(Toast.StepTimedOut).LogError("Workflow {workflow.name} step {workflow.step.index} ({workflow.step.name:l}) times out after {activity.duration_ms:N0} ms.");
            }
        }
        catch (OperationCanceledException)
        {
            about.Last.With(Toast.StepWasCancelled).LogError("Workflow {workflow.name} step {workflow.step.index} ({workflow.step.name:l}) has been cancelled after {activity.duration_ms:N0} ms.");

            // core: Let the workflow handle the cancellation.
            throw;
        }
        catch (Exception ex)
        {
            about.Last.With(Toast.StepCrashed).LogError(ex, "Workflow {workflow.name} step {workflow.step.index} ({workflow.step.name:l}) crashes after {activity.duration_ms:N0} ms with an exception.");
        }
    }

    public static class Toast
    {
        public static ActivityToast StepComplete { get; } = new(nameof(StepComplete));
        public static ActivityToast StepCommandLine { get; } = new(nameof(StepCommandLine));
        public static ActivityToast StepIsDisabled { get; } = new(nameof(StepIsDisabled));
        public static ActivityToast StepWasCancelled { get; } = new(nameof(StepWasCancelled));
        public static ActivityToast StepTimedOut { get; } = new(nameof(StepTimedOut));
        public static ActivityToast StepFailed { get; } = new(nameof(StepFailed));
        public static ActivityToast StepCrashed { get; } = new(nameof(StepCrashed));
    }
}