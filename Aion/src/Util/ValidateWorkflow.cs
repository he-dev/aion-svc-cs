using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Wiretap.Core;
using Wiretap.Extensions.Serilog.Core;

namespace Aion.Util;

public class ValidateWorkflow
(
    ILogger<ValidateWorkflow> logger,
    ObservableSink observableSink,
    IOptions<SchedulerOptions> schedulerOptions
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
    /// <returns><see langword="true"/> if validation logs no errors.</returns>
    public bool Config(WorkflowConfig workflow)
    {
        using var unsubscribe = observableSink.SubscribeBuffer(out var logEvents);
        using var about = logger.Baseline.BeginScopeAboutCaller();

        if (string.IsNullOrWhiteSpace(workflow.Cron))
        {
            about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Cron), "is null or empty");
        }
        else
        {
            try
            {
                _ = CronExpression.Parse(workflow.Cron);
            }
            catch (Exception e)
            {
                about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Cron), e.Message);
            }
        }

        foreach (var (key, value) in workflow.Variables ?? new Dictionary<string, string?>())
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Variables[key]), "is null or empty");
            }
        }

        if (workflow.Logger is not null)
        {
            var loggerPath = Path.Join(schedulerOptions.Value.Repository.Path, "loggers", $"{workflow.Logger}.json");
            if (!File.Exists(loggerPath))
            {
                about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Logger), $"{workflow.Logger} does not exist");
            }
        }

        if (workflow.Steps is null || workflow.Steps.Length == 0)
        {
            about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Steps), "is null or empty");
        }
        else
        {
            foreach (var (step, index) in workflow.Steps.Select((x, i) => (x, i)))
            {
                if (step is null)
                {
                    about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Steps[index]), "is null");
                }
                else
                {
                    StepConfig(step, index);
                }
            }
        }

        return !logEvents.WhereMin(LogLevel.Error).Any();
    }

    private void StepConfig(StepConfig step, int index)
    {
        using var about = logger.Baseline.BeginScopeAboutCaller();

        if (step.Name is not null && string.IsNullOrWhiteSpace(step.Name))
        {
            about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Steps[index].Name), "is empty");
        }

        if (string.IsNullOrWhiteSpace(step.FileName))
        {
            about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Steps[index].FileName), "is null or empty");
        }

        foreach (var (argument, i) in step.Arguments.Select((x, i) => (x, i)))
        {
            if (string.IsNullOrWhiteSpace(argument))
            {
                about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Steps[index].Arguments[i]), "is null or empty");
            }
        }

        foreach (var (key, value) in step.Environment)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Steps[index].Environment[key]), "is null or empty");
            }
        }

        if (step.WorkingDirectory is not null && !Directory.Exists(step.WorkingDirectory))
        {
            // todo: to validate or not to validate?
        }

        if (step.Timeout < TimeSpan.Zero && step.Timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            about.LogError("{workflow.property.name}: {workflow.property.issue}", WorkflowProperty.Path(x => x.Steps[index].Timeout), "is less than zero");
        }
    }

    /// <summary>
    /// Validates a workflow default configuration.
    /// </summary>
    /// <remarks>
    /// Logs validation results as errors by using <c>workflow.property.name</c> and <c>workflow.property.issue</c>.
    /// </remarks>
    /// <param name="workflow">The workflow configuration to validate.</param>
    /// <returns><see langword="true"/> if validation logs no errors.</returns>
    public bool ConfigDefault(WorkflowConfigDefault workflow)
    {
        using var unsubscribe = observableSink.SubscribeBuffer(out var logEvents);
        using var about = logger.Baseline.BeginScopeAboutCaller();

        var workflowProperty = new SelectProperty<WorkflowConfigDefault>();

        if (workflow.Variables is not null)
        {
            foreach (var (key, value) in workflow.Variables)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    about.LogError("{workflow.property.name}: {workflow.property.issue}", workflowProperty.Path(x => x.Variables[key]), "is null or empty");
                }
            }
        }

        if (workflow.Logger is not null)
        {
            var loggersPath = System.IO.Path.Join(schedulerOptions.Value.Repository.Path, "loggers", $"{workflow.Logger}.json");

            if (!System.IO.File.Exists(loggersPath))
            {
                about.LogError("{workflow.property.name}: {workflow.property.issue}", workflowProperty.Path(x => x.Logger), $"{workflow.Logger} does not exist");
            }
        }

        return !logEvents.WhereMin(LogLevel.Error).Any();
    }
}