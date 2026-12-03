using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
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
    ExecuteStep executeStep,
    ScheduleWorkflow scheduleWorkflow
)
{
    public async Task Invoke(string name, IReadOnlyList<string> customSteps, CancellationToken cancellationToken = default)
    {
        if (await loadWorkflow.Config(name) is { } config)
        {
            await Invoke(config, customSteps, cancellationToken);
        }
        else
        {
            var mode = customSteps.Count > 0 ? WorkflowMode.Custom : WorkflowMode.Default;
            await scheduleWorkflow.Deletion(mode, name, cancellationToken);
        }
    }

    public async Task Invoke(WorkflowConfig workflow, IReadOnlyList<string> customSteps, CancellationToken cancellationToken = default)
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
        templateVariables = workflow.Variables.Aggregate
        (
            templateVariables,
            (current, next) => current.Add(TemplateVariable.Workflow(next.Key, RenderTemplate.String(next.Value, scriptObject)))
        );

        scriptObject = templateVariables.ToScriptObject();

        var loggerPath = RenderTemplate.String(workflow.Logger, scriptObject);
        var workflowLoggerConfig = await loadWorkflow.Logger(loggerPath);
        workflowLoggerConfig = workflowLoggerConfig.MapFilePaths(path => RenderTemplate.String(path, scriptObject));

        var workflowLogger = createLogger.FromJsonOrDefault(workflowLoggerConfig) ?? global::Serilog.Core.Logger.None;
        using var unsubscribe = forkLogging.Into(new LoggerFork(workflowLogger));

        try
        {
            if (customSteps.Count == 0)
            {
                about.Tick.LogDebug("Executing default steps.");

                if (!workflow.Enabled)
                {
                    about.Last.With(Outro.Disabled).LogError("Workflow[{workflow.name:l}] is disabled.", workflow.Name);
                    return;
                }

                foreach (var step in workflow.Steps)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await executeStep.AsProcess(step, templateVariables, cancellationToken);
                }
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

            about.Last.With(Outro.Complete).LogInformation("Workflow {workflow.name} completes in {activity.duration_ms} ms.");
        }
        catch (OperationCanceledException)
        {
            about.Last.With(Outro.Cancelled).LogError("Workflow {workflow.name} has been canceled after {activity.duration_ms} ms.");
        }
        catch (Exception ex)
        {
            about.Last.With(Outro.Crashed).LogError(ex, "Workflow {workflow.name} crashed after {activity.duration_ms} ms.");
        }
    }

    public static class Outro
    {
        public static ActivityOutro Complete { get; } = new(nameof(Complete));
        public static ActivityOutro Disabled { get; } = new(nameof(Disabled));
        public static ActivityOutro Cancelled { get; } = new(nameof(Cancelled));
        public static ActivityOutro Crashed { get; } = new(nameof(Crashed));
    }
}