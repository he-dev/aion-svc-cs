using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Specs;
using Aion.Util;
using Aion.Util.Dotnet;
using Aion.Util.Wiretap;
using Microsoft.Extensions.Logging;
using Wiretap.Core;

namespace Aion.Core.Magic.Workflows;

public class ExecuteStep
(
    ILogger<ExecuteStep> logger,
    StartProcess startProcess
)
{
    public async Task AsProcess(StepSpec step, ImmutableList<IVariableGroup> variables, CancellationToken cancellationToken = default)
    {
        using var about = logger.Baseline.BeginScopeAbout<ExecuteStep>
        ([
            ("workflow.step.index", step.Index),
            ("workflow.step.name", step.Name),
        ]);
        about.Zero.LogInformation("Step {workflow.step.index:l} executing...", step.Index);

        if (!step.Enabled)
        {
            about.Last.With(Outro.Skipped).LogInformation("Step {workflow.step.index:l} is disabled.", step.Index);
            return;
        }

        variables =
        [
            .. variables, new StepVariableGroup
            {
                Index = step.Index,
                Name = step.Name
            }
        ];


        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // core: Set the timeout for the process.
            // meta: This might throw on timeout out of range, so let's initialize it first.
            using var timeoutCts = new CancellationTokenSource(step.Timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);
            try
            {
                // note: Renderings should be superfast. It does not matter that they are inside the timeout.
                var success = await startProcess.Invoke
                (
                    step.FileName.Render(variables),
                    step.Arguments.Select(arg => arg.Render(variables)).Join(" "),
                    step.WorkingDirectory,
                    step.Environment.ToDictionary(x => x.Key, x => x.Value.Render(variables)),
                    linkedCts.Token
                );

                if (success)
                {
                    about.Last.With(Outro.Complete).LogInformation("Step {workflow.step.index:l} completes in {activity.duration_ms:l} ms.");
                }
                else
                {
                    about.Last.With(Outro.ProcessError).LogError("Step {workflow.step.index:l} fails after {activity.duration_ms:l} ms.");
                }
            }
            // core: Allow the workflow to continue only when it's the step that was canceled.
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                about.Last.With(Outro.Timeout).LogError("Step {workflow.step.index:l} times out after {activity.duration_ms:l} ms.");
            }
        }
        catch (OperationCanceledException)
        {
            about.Last.With(Outro.Cancelled).LogError("Step {workflow.step.index:l} has been cancelled after {activity.duration_ms:l} ms.");
            // core: Let the workflow handle the cancellation.
            throw;
        }
        catch (Exception ex)
        {
            about.Last.With(Outro.ServerError).LogError(ex, "Step {workflow.step.index:l} fails after {activity.duration_ms:l} ms with an exception.");
        }
    }

    public static class Outro
    {
        public static readonly ActivityOutro Complete = new(nameof(Complete));
        public static readonly ActivityOutro Skipped = new(nameof(Skipped));
        public static readonly ActivityOutro Cancelled = new(nameof(Cancelled));
        public static readonly ActivityOutro Timeout = new(nameof(Timeout));
        public static readonly ActivityOutro ProcessError = new(nameof(ProcessError));
        public static readonly ActivityOutro ServerError = new(nameof(ServerError));
    }
}