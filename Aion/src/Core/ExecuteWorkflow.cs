using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
using Aion.Util.Scriban;
using Aion.Util.Serilog;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Util;

namespace Aion.Core;

public class ExecuteWorkflow
(
    ILogger<ExecuteWorkflow> logger,
    IOptions<SchedulerOptions> schedulerOptions,
    LoadWorkflow loadWorkflow,
    CreateLogger createLogger,
    ObservableSink observableSink,
    ExecuteStep executeStep,
    ScheduleWorkflow scheduleWorkflow
)
{
    public async Task<bool> WhenExists(string name, IReadOnlyList<string> customSteps, CancellationToken cancellationToken = default)
    {
        if (await loadWorkflow.Config(name) is { } config)
        {
            await Invoke(config, customSteps, cancellationToken);
            return true;
        }

        return false;
    }

    public async Task Invoke(WorkflowConfig workflow, IReadOnlyList<string> customSteps, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);

        using var scope = logger.BeginScopeAbout("executing-workflow", ActivityStory.Baseline, ("workflow.name", workflow.Name));
        logger.Wired.Init.LogDebug("{activity.about:l}: {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope, Wired.FromScope);

        try
        {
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
            var workflowLoggerConfig = loggerPath is null ? null : await loadWorkflow.Logger(loggerPath);
            workflowLoggerConfig = workflowLoggerConfig.MapFilePaths(path => RenderTemplate.String(path, scriptObject));

            var workflowLogger = createLogger.FromJsonOrDefault(workflowLoggerConfig) ?? global::Serilog.Core.Logger.None;
            using var unsubscribe = observableSink.Subscribe(workflowLogger.Write);

            if (customSteps is { Count: > 0 })
            {
                await Custom(workflow, templateVariables, customSteps, cancellationToken);
            }
            else
            {
                await Default(workflow, templateVariables, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            logger.Wired.Halt.Properties(Branch.WhenCancelled).LogInformation
            (
                "Execute workflow {workflow.name} - {activity.event:l}: cancellation after {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope
            );
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.Properties(Branch.WhenCrash).LogInformation
            (
                ex, "Execute workflow {workflow.name} - {activity.event:l}: unknown exception after {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope
            );
        }
    }

    private async Task Default
    (
        WorkflowConfig workflow,
        ImmutableList<TemplateVariable> templateVariables,
        CancellationToken cancellationToken
    )
    {
        if (!workflow.Enabled)
        {
            logger.Wired.Veto.Properties(Branch.WhenDisabled).LogError("Execute workflow {workflow.name} - {activity.event:l}: disabled.", Wired.FromScope, Wired.FromScope);
            return;
        }

        foreach (var step in workflow.Steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await executeStep.AsProcess(step, templateVariables, cancellationToken);
        }

        logger.Wired.Okay.Properties(Branch.WhenDefaultSteps).LogInformation
        (
            "Execute workflow {workflow.name} - {activity.event:l}: in {activity.duration_ms:N0} ms.",
            Wired.FromScope, Wired.FromScope, Wired.FromScope
        );
    }

    private async Task Custom
    (
        WorkflowConfig workflow,
        ImmutableList<TemplateVariable> templateVariables,
        IReadOnlyList<string> customSteps,
        CancellationToken cancellationToken
    )
    {
        foreach (var name in customSteps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (workflow.Steps.SingleOrDefault(s => name.Equals(s.Name, StringComparison.InvariantCultureIgnoreCase)) is { } step)
            {
                await executeStep.AsProcess(step with { Enabled = true }, templateVariables, cancellationToken);
            }
            else
            {
                logger.Wired.Tick.Properties(Branch.WhenCustomStepNotFound).LogError("Execute step {workflow.step.name} - {activity.event:l}: does not exist.", name, Wired.FromScope);
            }
        }

        logger.Wired.Okay.Properties(Branch.WhenCustomSteps).LogInformation
        (
            "Execute workflow {workflow.name} - {activity.event:l}: in {activity.duration_ms:N0} ms.",
            Wired.FromScope, Wired.FromScope, Wired.FromScope
        );
    }

    public static class Branch
    {
        public static ActivityBranch WhenCrash { get; } = new(nameof(WhenCrash));
        public static ActivityBranch WhenDisabled { get; } = new(nameof(WhenDisabled));
        public static ActivityBranch WhenCancelled { get; } = new(nameof(WhenCancelled));
        public static ActivityBranch WhenDefaultSteps { get; } = new(nameof(WhenDefaultSteps));
        public static ActivityBranch WhenCustomSteps { get; } = new(nameof(WhenCustomSteps));
        public static ActivityBranch WhenCustomStepNotFound { get; } = new(nameof(WhenCustomStepNotFound));
    }
}