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
using Wiretap.Util;

namespace Aion.Core.Story.Workflows;

public class ExecuteStep
(
    ILogger<ExecuteStep> logger,
    ExecuteProcess executeProcess
)
{
    /// <summary>Executes a step as a process.</summary>
    /// <remarks>Logs <c>activity.branch</c>.</remarks>
    public async Task AsProcess
    (
        StepConfig step,
        IImmutableList<TemplateVariable> templateVariables,
        CancellationToken cancellationToken = default
    )
    {
        using var scope = logger.BeginScopeAboutCaller
        ([
            ("workflow.step.index", step.Index),
            ("workflow.step.name", step.Name),
        ]);
        logger.With.Internal.LogDebug("Execute step {workflow.step.index} - {@activity.toast}.", step.Index, ActivityToast.Next);

        if (!step.Enabled)
        {
            logger.With.Last.Properties(Branch.WhenDisabled).LogInformation("Execute step {workflow.step.index} - {@activity.toast}: disabled.", step.Index, ActivityToast.Veto);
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

                var fileName = RenderTemplate.String(step.FileName, scriptObject);
                var arguments = step.Arguments.Select(arg => RenderTemplate.String(arg, scriptObject).Trim()).ToList();

                logger.LogInformation
                (
                    "Execute step {workflow.step.index} - {@activity.toast}: file-name={workflow.step.file_name}; arguments={workflow.step.arguments}.",
                    step.Index, ActivityToast.Next, fileName, arguments
                );

                var processInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments.Join(" ").Trim(),
                    WorkingDirectory = step.WorkingDirectory,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };

                foreach (var (name, value) in step.Environment.ToDictionary(x => x.Key, x => RenderTemplate.String(x.Value, scriptObject)))
                {
                    processInfo.Environment[name] = value;
                }

                if (await executeProcess.Invoke(processInfo, linkedCts.Token))
                {
                    logger.With.Last.Properties(ActivityBranch.Main).LogInformation
                    (
                        "Execute step {workflow.step.index} - {@activity.toast}: in {activity.duration_ms:N0} ms.",
                        step.Index, ActivityToast.Okay, scope.ElapsedMs
                    );
                }
                else
                {
                    logger.With.Last.Properties(ActivityBranch.Main).LogError
                    (
                        "Execute step {workflow.step.index} - {@activity.toast}: after {activity.duration_ms:N0} ms.",
                        step.Index, ActivityToast.Fail, scope.ElapsedMs
                    );
                }
            }
            // core: Allow the workflow to continue only when the step timed out.
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                logger.With.Last.Properties(Branch.WhenTimeout).LogError
                (
                    "Execute step {workflow.step.index} - {@activity.toast}: timeout after {activity.duration_ms:N0} ms.",
                    step.Index, ActivityToast.Veto, scope.ElapsedMs
                );
            }
        }
        catch (OperationCanceledException)
        {
            logger.With.Last.Properties(Branch.WhenCancelled).LogError
            (
                "Execute step {workflow.step.index} - {@activity.toast}: cancellation after {activity.duration_ms:N0} ms.",
                step.Index, ActivityToast.Veto, scope.ElapsedMs
            );

            // core: Let the workflow handle the cancellation.
            throw;
        }
        catch (Exception ex)
        {
            logger.With.Last.Properties(ActivityBranch.WhenCrash).LogError
            (
                ex, "Execute step {workflow.step.index} - {@activity.toast}: crash after {activity.duration_ms:N0} ms.",
                step.Index, ActivityToast.Fail, scope.ElapsedMs
            );
        }
    }

    public static class Branch
    {
        public static ActivityBranch WhenDisabled { get; } = new(nameof(WhenDisabled));
        public static ActivityBranch WhenCancelled { get; } = new(nameof(WhenCancelled));
        public static ActivityBranch WhenTimeout { get; } = new(nameof(WhenTimeout));
    }
}