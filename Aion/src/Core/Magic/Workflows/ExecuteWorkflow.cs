using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Scheduler;
using Aion.Data.Specs;
using Aion.Util;
using Aion.Util.Scriban;
using Aion.Util.Serilog;
using Aion.Util.Wiretap;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wiretap.Core;

namespace Aion.Core.Magic.Workflows;

public class ExecuteWorkflow
(
    ILogger<ExecuteWorkflow> logger,
    IOptions<SchedulerOptions> schedulerOptions,
    LoadWorkflow loadWorkflow,
    CreateLogger createLogger,
    ForkLogging forkLogging,
    ExecuteStep executeStep
)
{
    public async Task Invoke(WorkflowSpec workflow, IReadOnlyList<string> customSteps, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);

        using var about = logger.Baseline.BeginScopeAbout<ExecuteWorkflow>
        ([
            ("workflow.name", workflow.Name),
        ]);
        about.Zero.LogDebug(null);

        var templateVariables =
            ImmutableList<TemplateVariable>
                .Empty
                .Add(TemplateVariable.Repository("Path", schedulerOptions.Value.Repository.Path))
                .Add(TemplateVariable.Repository("Name", schedulerOptions.Value.Repository.Name))
                .Add(TemplateVariable.Workflow("Name", workflow.Name))
                .Add(TemplateVariable.Workflow("Mode", WorkflowMode.Default));

        var scriptObject = templateVariables.ToScriptObject();

        // core: Render workflow-variables before passing them to steps.
        templateVariables =
            workflow
                .Variables
                .Aggregate
                (
                    templateVariables,
                    (current, next) => current.Add(TemplateVariable.Workflow(next.Key, RenderTemplate.String(next.Value, scriptObject)))
                );

        scriptObject = templateVariables.ToScriptObject();

        var loggerPath = RenderTemplate.String(workflow.LoggerPath, scriptObject);
        var workflowLoggerConfig = await loadWorkflow.Logger(loggerPath);
        workflowLoggerConfig = workflowLoggerConfig.MapFilePaths(path => RenderTemplate.String(path, scriptObject));

        var workflowLogger = createLogger.FromJsonOrDefault(workflowLoggerConfig) ?? global::Serilog.Core.Logger.None;
        using var unsubscribe = forkLogging.Into(new LoggerFork(workflowLogger));

        try
        {
            if (customSteps.Count == 0)
            {
                if (!workflow.Enabled)
                {
                    about.Tick.LogError("Workflow[{workflow.name:l}] is disable.", workflow.Name);
                    return;
                }

                about.Tick.LogDebug("Executing default steps.");
                foreach (var step in workflow.Steps)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await executeStep.AsProcess(step, templateVariables, cancellationToken);
                }

                about.Last.With(("workflow.status", "complete")).LogInformation("Workflow '{workflow.name}' is {workflow.status} in {activity.duration_ms:N0} ms.");
            }
            else
            {
                about.Tick.LogDebug("Executing custom steps: {workflow.steps}.", customSteps);

                foreach (var name in customSteps)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (workflow.Steps.SingleOrDefault(s => name.Equals(s.Name, StringComparison.InvariantCultureIgnoreCase)) is { } step)
                    {
                        await executeStep.AsProcess(step with { Enabled = true }, templateVariables, cancellationToken);
                    }
                    else
                    {
                        about.Tick.LogError("Skipping step '{workflow.step.name}' because it does not exist.", name);
                    }
                }
            }
        }
        catch
            (OperationCanceledException)
        {
            about.Last.With(("workflow.status", "canceled")).LogError("Workflow '{workflow.name}' is {workflow.status} after {activity.duration_ms:N0} ms.");
        }
        catch (Exception ex)
        {
            about.Last.With(("workflow.status", "failed")).LogError(ex, "Workflow '{workflow.name}' has {workflow.status} after {activity.duration_ms:N0} ms.");
        }
    }

    public static class Outro
    {
        public static ActivityOutro Complete { get; } = new(nameof(Complete));
        public static ActivityOutro Disabled { get; } = new(nameof(Disabled));
        public static ActivityOutro Cancelled { get; } = new(nameof(Cancelled));
        public static ActivityOutro Failed { get; } = new(nameof(Failed));
        public static ActivityOutro Crashed { get; } = new(nameof(Crashed));
    }
}