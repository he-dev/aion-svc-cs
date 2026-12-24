using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
using Aion.Util.Scriban;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class ExecuteWorkflow
(
    ILogger<ExecuteWorkflow> logger,
    IOptions<SchedulerOptions> schedulerOptions,
    SubscribeWorkflowLogger subscribeWorkflowLogger,
    ExecuteStep executeStep
)
{
    public async Task WhenEnabled(WorkflowConfig workflow, WorkflowMode workflowMode, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);

        var executionId = Guid.NewGuid().ToString("N");
        LogEventProperty execution = ("workflow.execution_id", executionId);
        using var scope = logger.BeginScopeAbout(Code<ExecuteWorkflow>.WithCaller().Kebab, ActivityStory.Baseline, ("workflow.name", workflow.Name), execution);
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

        var context = new WorkflowRenderingContext(workflow.Variables)
        {
            ExecutionId = executionId,
            RepositoryHome = schedulerOptions.Value.Repository.Path,
            RepositoryName = schedulerOptions.Value.Repository.Name,
            WorkflowName = workflow.Name,
            WorkflowMode = workflowMode
        };

        // The subscription must outlive both catch blocks to record cancellation and failure.
        using var subscription = await subscribeWorkflowLogger.WhenConfigured(workflow.Logger, context, filter: execution);

        try
        {
            foreach (var step in workflow.Steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await executeStep.AsProcess(step, context, cancellationToken);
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

public sealed class WorkflowRenderingContext(IReadOnlyDictionary<string, string> variables) : IEnumerable<TemplateVariable>
{
    /// <summary>Identifies a single workflow execution independently of its distributed trace.</summary>
    public required string ExecutionId { get; init; }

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

public sealed class StepRenderingContext(WorkflowRenderingContext workflow) : IEnumerable<TemplateVariable>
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
