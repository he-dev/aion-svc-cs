using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data.Configs;
using Aion.Util;
using Aion.Util.Dotnet;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class ExecuteStep
(
    ILogger<ExecuteStep> logger,
    RenderWorkflow renderWorkflow,
    StartProcess startProcess
)
{
    /// <summary>Renders and executes an enabled step.</summary>
    /// <remarks>Logs <c>activity.branch</c>.</remarks>
    public async Task WhenEnabled
    (
        WorkflowConfig workflow,
        StepConfig step,
        CancellationToken cancellationToken = default
    )
    {
        using var scope = logger.BeginScopeAboutCaller
        ([
            ActivityStory.Baseline,
            ("workflow.step.index", step.Index),
            ("workflow.step.name", step.Name),
        ]);
        logger.Wired.Init.LogDebug("Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}.", Wired.FromScope, Wired.FromScope, Wired.FromScope);

        if (!step.Enabled)
        {
            logger.Wired.Veto.Properties(Branch.WhenDisabled)
                .LogInformation("Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: disabled.", Wired.FromScope, Wired.FromScope, Wired.FromScope);

            return;
        }

        try
        {
            // core: Throwing it inside the try/catch so that it can be logged here.
            cancellationToken.ThrowIfCancellationRequested();

            // core: The timeout includes rendering the step.
            using var timeoutCts = new CancellationTokenSource(step.Timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);

            // note: Template variable renderings are small and fast. It does not matter that they are inside the timeout.
            try
            {
                step = renderWorkflow.Step(workflow, step);
                if (await AsProcess(step, linkedCts.Token))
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
        catch (RenderTemplateException)
        {
            logger.Wired.Halt.LogError
            (
                "Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: template rendering failed.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope
            );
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

    private Task<bool> AsProcess(StepConfig step, CancellationToken cancellationToken)
    {
        logger.Wired.Tick.LogInformation
        (
            "Execute step {workflow.name}[{workflow.step.index}] - {activity.event:l}: FileName={workflow.step.file_name}; Arguments={workflow.step.arguments}.",
            Wired.FromScope, Wired.FromScope, Wired.FromScope, step.FileName, step.Arguments
        );

        var processInfo = new ProcessStartInfo
        {
            FileName = step.FileName,
            Arguments = step.Arguments.Join(" ").Trim(),
            WorkingDirectory = step.WorkingDirectory,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (var (name, value) in step.Environment)
        {
            processInfo.Environment[name] = value;
        }

        return startProcess.WaitForExit(processInfo, cancellationToken);
    }

    public static class Branch
    {
        public static ActivityBranch WhenDisabled { get; } = new(nameof(WhenDisabled));
        public static ActivityBranch WhenCancelled { get; } = new(nameof(WhenCancelled));
        public static ActivityBranch WhenTimeout { get; } = new(nameof(WhenTimeout));
    }
}
