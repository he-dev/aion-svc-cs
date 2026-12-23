using System;
using System.Collections;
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
    ExecuteStep executeStep
)
{
    public async Task WhenEnabled(WorkflowConfig workflow, WorkflowMode workflowMode, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);

        using var scope = logger.BeginScopeAbout(Code<ExecuteWorkflow>.WithCaller().Kebab, ActivityStory.Baseline, ("workflow.name", workflow.Name));
        logger.Wired.Init.LogDebug("{activity.about:l}: {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope, Wired.FromScope);

        if (!workflow.Enabled)
        {
            logger.Wired.Veto.LogError("Execute workflow {workflow.name} - {activity.event:l}: disabled.", Wired.FromScope, Wired.FromScope);
            return;
        }

        if (!workflow.Steps.Any(s => s.Enabled))
        {
            logger.Wired.Veto.LogError("Execute workflow {workflow.name} - {activity.event:l}: no steps to execute.", Wired.FromScope, Wired.FromScope);
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var templateVariables =
                ImmutableList<TemplateVariable>
                    .Empty
                    .Add(TemplateVariable.Repository("Path", schedulerOptions.Value.Repository.Path))
                    .Add(TemplateVariable.Repository("Name", schedulerOptions.Value.Repository.Name))
                    .Add(TemplateVariable.Workflow("Name", workflow.Name))
                    .Add(TemplateVariable.Workflow("Mode", workflowMode));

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

            foreach (var step in workflow.Steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await executeStep.AsProcess(step, templateVariables, cancellationToken);
            }

            logger.Wired.Okay.LogInformation
            (
                "Execute workflow {workflow.name} - {activity.event:l}: in {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope
            );
        }
        catch (OperationCanceledException)
        {
            logger.Wired.Halt.LogInformation
            (
                "Execute workflow {workflow.name} - {activity.event:l}: cancellation after {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope
            );
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.LogInformation
            (
                ex, "Execute workflow {workflow.name} - {activity.event:l}: unknown exception after {activity.duration_ms:N0} ms.",
                Wired.FromScope, Wired.FromScope, Wired.FromScope
            );
        }
    }
}

public sealed class WorkflowExecutionContext(IReadOnlyDictionary<string, string> variables) : IEnumerable<TemplateVariable>
{
    /// <summary>Identifies a single workflow execution independently of its distributed trace.</summary>
    public Guid ExecutionId { get; } = Guid.NewGuid();

    public required SlashPath RepositoryHome { get; init; }
    public required string RepositoryName { get; init; }
    public required string WorkflowName { get; init; }
    public required WorkflowMode WorkflowMode { get; init; }

    public IReadOnlyDictionary<string, string> WorkflowVariables
    {
        get
        {
            if (field is not null)
            {
                return field;
            }

            // note: Using only constants keeps rendering independent of declaration order.
            var scriptObject = Constant().ToScriptObject();
            return field = variables.ToDictionary
            (
                variable => variable.Key,
                variable => RenderTemplate.String(variable.Value, scriptObject)
            );
        }
    }

    private IEnumerable<TemplateVariable> Constant()
    {
        yield return TemplateVariable.Repository("Path", RepositoryHome.Value);
        yield return TemplateVariable.Repository("Name", RepositoryName);
        yield return TemplateVariable.Workflow("Name", WorkflowName);
        yield return TemplateVariable.Workflow("Mode", WorkflowMode);
        yield return TemplateVariable.Workflow("ExecutionId", ExecutionId);
    }

    public IEnumerator<TemplateVariable> GetEnumerator()
    {
        foreach (var variable in Constant())
        {
            yield return variable;
        }

        foreach (var (name, value) in WorkflowVariables)
        {
            yield return TemplateVariable.Workflow(name, value);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class StepExecutionContext(WorkflowExecutionContext workflow) : IEnumerable<TemplateVariable>
{
    public required int StepIndex { get; init; }
    public required string? StepName { get; init; }
    public required string? TraceId { get; init; }
    public required string? SpanId { get; init; }

    public IEnumerator<TemplateVariable> GetEnumerator()
    {
        foreach (var variable in workflow)
        {
            yield return variable;
        }

        yield return TemplateVariable.Trace("Id", TraceId);
        yield return TemplateVariable.Trace("SpanId", SpanId);
        yield return TemplateVariable.Step("Index", StepIndex);
        yield return TemplateVariable.Step("Name", StepName);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
