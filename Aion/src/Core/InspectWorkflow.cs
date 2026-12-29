using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Text.Json.Nodes;
using Aion.Data.Configs;
using Aion.Util;
using Aion.Util.Serilog;
using Microsoft.Extensions.Logging;
using Quartz;
using Serilog.Events;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;
using Wiretap.Util;

namespace Aion.Core;

public class InspectWorkflow
(
    ILogger<InspectWorkflow> logger,
    ObservableSink observableSink
)
{
    private static readonly SelectProperty<WorkflowConfig> WorkflowProperty = new();

    /// <summary>
    /// Validates a workflow configuration and its steps.
    /// </summary>
    /// <remarks>
    /// Logs validation results as errors by using <c>workflow.property.name</c> and <c>workflow.property.issue</c>.
    /// </remarks>
    /// <param name="workflow">The workflow configuration to validate.</param>
    /// <returns>The number of issues found in this file.</returns>
    public int Statically(WorkflowConfig workflow)
    {
        var logEvents = new LogEventBuffer();
        using var scope = logger.BeginScopeAbout(Code.CallerOf<InspectWorkflow>(), [ActivityStory.Baseline, ("workflow.name", workflow.Name)]);
        using var unsubscribe =
            observableSink
                .ForCurrentTrace()
                .Where(e => e.Level >= LogEventLevel.Error)
                .Subscribe(logEvents);

        if (string.IsNullOrWhiteSpace(workflow.Cron))
        {
            logger.Wired.Tick.LogError
            (
                "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Cron), "is null or empty"
            );
        }
        else
        {
            try
            {
                _ = CronExpression.Parse(workflow.Cron);
            }
            catch (Exception e)
            {
                logger.Wired.Tick.LogError
                (
                    "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                    Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Cron), e.Message
                );
            }
        }

        Statically(workflow.Variables);

        if (workflow.Steps.IsDefaultOrEmpty)
        {
            logger.Wired.Tick.LogError
            (
                "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Steps), "is null or empty"
            );
        }
        else
        {
            foreach (var (step, index) in workflow.Steps.Select((x, i) => (x, i)))
            {
                if (step is null)
                {
                    logger.Wired.Tick.LogError
                    (
                        "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                        Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Steps[index]), "is null"
                    );
                }
                else
                {
                    Statically(step, index);
                }
            }
        }

        logger.Wired.Okay.LogInformation("Inspect workflow {workflow.name} - {activity.event:l}: violations={workflow.issue_count}", Wired.FromScope, Wired.FromScope, logEvents.Count);

        return logEvents.Count;
    }

    private void Statically(StepConfig step, int index)
    {
        using var about = logger.BeginScopeAbout(Code.CallerOf<InspectWorkflow>(), [ActivityStory.Baseline]);

        if (step.Name is not null && string.IsNullOrWhiteSpace(step.Name))
        {
            logger.Wired.Tick.LogError
            (
                "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Steps[index].Name), "is empty"
            );
        }

        if (string.IsNullOrWhiteSpace(step.FileName))
        {
            logger.Wired.Tick.LogError
            (
                "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Steps[index].FileName), "is null or empty"
            );
        }

        foreach (var (argument, i) in step.Arguments.Select((x, i) => (x, i)))
        {
            if (string.IsNullOrWhiteSpace(argument))
            {
                logger.Wired.Tick.LogError
                (
                    "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                    Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Steps[index].Arguments[i]), "is null or empty"
                );
            }
        }

        foreach (var (key, value) in step.Environment)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                logger.Wired.Tick.LogError
                (
                    "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                    Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Steps[index].Environment[key]), "is null or empty"
                );
            }
        }

        if (step.WorkingDirectory is not null && !Directory.Exists(step.WorkingDirectory))
        {
            // todo: to validate or not to validate?
        }

        if (step.Timeout < TimeSpan.Zero && step.Timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            logger.Wired.Tick.LogError
            (
                "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Steps[index].Timeout), "is less than zero"
            );
        }
    }

    /// <summary> Validates a workflow default configuration. </summary>
    /// <remarks>
    /// Logs validation results as errors by using <c>workflow.property.name</c> and <c>workflow.property.issue</c>.
    /// </remarks>
    /// <param name="workflow">The workflow configuration to validate.</param>
    /// <returns>The number of issues found in this file.</returns>
    public int Statically(WorkflowConfigDefault workflow)
    {
        var logEvents = new LogEventBuffer();
        using var scope = logger.BeginScopeAbout(Code.CallerOf<InspectWorkflow>(), [ActivityStory.Baseline]);
        using var unsubscribe =
            observableSink
                .ForCurrentTrace()
                .Where(e => e.Level >= LogEventLevel.Error)
                .Subscribe(logEvents);

        Statically(workflow.Variables);

        return logEvents.Count;
    }

    private void Statically(ImmutableDictionary<string, JsonValue> variables)
    {
        // Only declarations within the same file compete for a template variable.
        foreach (var names in variables.Keys.GroupBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            if (names.Count() > 1)
            {
                logger.Wired.Tick.LogError
                (
                    "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}; Names={workflow.variable.names}",
                    Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Variables), "conflicting variable names", names.ToArray()
                );
            }
        }

        foreach (var (key, jsonValue) in variables)
        {
            if (key.Equals("Name", StringComparison.OrdinalIgnoreCase) || key.Equals("Mode", StringComparison.OrdinalIgnoreCase))
            {
                logger.Wired.Tick.LogError
                (
                    "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                    Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Variables[key]), "is reserved"
                );
            }

            if (jsonValue is null || jsonValue.TryGetValue<string>(out var text) && string.IsNullOrWhiteSpace(text))
            {
                logger.Wired.Tick.LogError
                (
                    "Inspect workflow {workflow.name} - {activity.event:l}; Property={workflow.property.name:l}; Issue={workflow.property.issue}",
                    Wired.FromScope, Wired.FromScope, WorkflowProperty.Path(x => x.Variables[key]), "is null or empty"
                );
            }
        }
    }
}