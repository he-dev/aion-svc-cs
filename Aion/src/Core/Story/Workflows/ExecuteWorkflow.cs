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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Util;

namespace Aion.Core.Story.Workflows;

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

        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Baseline, ("workflow.name", workflow.Name),]);

        logger.With.First.LogDebug("Execute workflow {workflow.name} - {activity.toast}.", workflow.Name, ActivityToast.Next);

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

        try
        {
            if (customSteps.Count == 0)
            {
                if (!workflow.Enabled)
                {
                    logger.With.Last.Properties(Branch.WhenDisabled).LogError("Execute workflow {workflow.name} - {@activity.toast}: disabled.", workflow.Name, ActivityToast.Veto);
                    return;
                }

                foreach (var step in workflow.Steps)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await executeStep.AsProcess(step, templateVariables, cancellationToken);
                }

                logger
                    .With
                    .Last
                    .Properties(Branch.WhenDefaultSteps)
                    .Duration(scope.Elapsed)
                    .LogInformation
                    (
                        "Execute workflow {workflow.name} - {@activity.toast}: in {activity.duration_ms:N0} ms.",
                        workflow.Name, ActivityToast.Okay, scope.Elapsed.TotalMilliseconds
                    );
            }
            else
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
                        logger
                            .With
                            .Properties(Branch.WhenCustomStepNotFound)
                            .LogError("Execute step {workflow.step.name} - {@activity.toast}: does not exist.", name, ActivityToast.Veto);
                    }
                }

                logger
                    .With
                    .Last
                    .Properties(Branch.WhenCustomSteps)
                    .Duration(scope.Elapsed)
                    .LogInformation
                    (
                        "Execute workflow {workflow.name} - {@activity.toast}: in {activity.duration_ms:N0} ms.",
                        workflow.Name, ActivityToast.Okay, scope.Elapsed.TotalMilliseconds
                    );
            }
        }
        catch (OperationCanceledException)
        {
            logger
                .With
                .Last
                .Properties(Branch.WhenCancelled)
                .Duration(scope.Elapsed)
                .LogInformation
                (
                    "Execute workflow {workflow.name} - {@activity.toast}: cancellation after {activity.elapsed_ms:N0} ms.",
                    workflow.Name, ActivityToast.Veto, scope.Elapsed.TotalMilliseconds
                );
        }
        catch (Exception ex)
        {
            logger
                .With
                .Last
                .Properties(ActivityBranch.WhenCrash)
                .Duration(scope.Elapsed)
                .LogInformation
                (
                    "Execute workflow {workflow.name} - {@activity.toast}: unknown exception after {activity.elapsed_ms:N0} ms.",
                    workflow.Name, ActivityToast.Fail, scope.Elapsed.TotalMilliseconds
                );
        }
    }

    public static class Branch
    {
        public static ActivityBranch WhenDisabled { get; } = new(nameof(WhenDisabled));
        public static ActivityBranch WhenCancelled { get; } = new(nameof(WhenCancelled));
        public static ActivityBranch WhenDefaultSteps { get; } = new(nameof(WhenDefaultSteps));
        public static ActivityBranch WhenCustomSteps { get; } = new(nameof(WhenCustomSteps));
        public static ActivityBranch WhenCustomStepNotFound { get; } = new(nameof(WhenCustomStepNotFound));
    }
}