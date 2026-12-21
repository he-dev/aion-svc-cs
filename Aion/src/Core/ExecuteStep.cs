using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Util;
using Aion.Util.Dotnet;
using Aion.Util.Scriban;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class ExecuteStep
(
    ILogger<ExecuteStep> logger,
    StartProcess startProcess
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
            ActivityStory.Baseline,
            ("workflow.step.index", step.Index),
            ("workflow.step.name", step.Name),
        ]);
        logger.Wired.Init
            .LogDebug("Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}.", Wired.FromScope, Wired.FromScope, Wired.FromScope);

        if (!step.Enabled)
        {
            logger.Wired.Veto.Properties(Branch.WhenDisabled)
                .LogInformation("Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: disabled.", Wired.FromScope, Wired.FromScope, Wired.FromScope);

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

                logger.Wired.Tick.LogInformation
                (
                    "Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: FileName={workflow.step.file_name}; Arguments={workflow.step.arguments}.",
                    Wired.FromScope, Wired.FromScope, Wired.FromScope, fileName, arguments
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

                if (await startProcess.WaitForExit(processInfo, linkedCts.Token))
                {
                    logger.Wired.Okay.Properties(ActivityBranch.Default).LogInformation
                    (
                        "Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: in {activity.duration_ms:N0} ms.",
                        Wired.FromScope, Wired.FromScope, Wired.FromScope, Wired.FromScope
                    );
                }
                else
                {
                    logger.Wired.Fail.Properties(ActivityBranch.Default).LogError
                    (
                        "Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: after {activity.duration_ms:N0} ms.",
                        Wired.FromScope, Wired.FromScope, Wired.FromScope, Wired.FromScope
                    );
                }
            }
            // core: Allow the workflow to continue only when the step timed out.
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                logger.Wired.Halt.Properties(Branch.WhenTimeout).LogError
                (
                    "Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: timeout after {activity.duration_ms:N0} ms.",
                    Wired.FromScope, Wired.FromScope, Wired.FromScope, Wired.FromScope
                );
            }
        }
        catch (OperationCanceledException)
        {
            logger.Wired.Halt.Properties(Branch.WhenCancelled).LogError
            (
                "Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: cancellation after {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope, Wired.FromScope
            );

            // core: Let the workflow handle the cancellation.
            throw;
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.Properties(ActivityBranch.Default).LogError
            (
                ex, "Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: crash after {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope, Wired.FromScope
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