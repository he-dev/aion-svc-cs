using System;
using System.Collections.Generic;
using System.Linq;
using Aion.Data.Configs;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Specs;

public sealed class WorkflowSteps
(
    ILogger<WorkflowSteps> logger,
    IEnumerable<ISpec<StepConfig>> stepSpecs
) : ISpec<WorkflowConfig>
{
    public void LogErrorsIn(WorkflowConfig workflow)
    {
        if (workflow.Steps.IsDefaultOrEmpty)
        {
            logger.Wired.Tick.LogError
            (
                "{config.issue:l} in config {config.name}",
                "Missing steps", Wired.FromScope
            );
            return;
        }

        var nullSteps = workflow.Steps.Index().ToLookup(entry => entry.Item is null);

        // core: Steps must not be null.
        if (nullSteps[true].Any())
        {
            foreach (var (index, step) in nullSteps[true])
            {
                logger.Wired.Tick.LogError
                (
                    "{config.issue:l} at index {config.step.index} in config {config.name}",
                    "Null step", index, Wired.FromScope
                );
            }

            return;
        }

        var stepNames = workflow.Steps.Index().ToLookup
        (
            entry => string.IsNullOrWhiteSpace(entry.Item.Name) ? string.Empty : entry.Item.Name,
            StringComparer.OrdinalIgnoreCase
        );

        // core: Steps must have non-empty names.
        if (stepNames[string.Empty].Any())
        {
            foreach (var (index, step) in stepNames[string.Empty])
            {
                logger.Wired.Tick.LogError
                (
                    "{config.issue:l} at index {config.step.index} in config {config.name}",
                    "Missing step name", index, Wired.FromScope
                );
            }

            return;
        }

        var stepNameDuplicates = stepNames.ToLookup(group => group.Count() > 1);

        // core: Step names must be unique.
        if (stepNameDuplicates[true].Any())
        {
            foreach (var steps in stepNameDuplicates[true])
            {
                logger.Wired.Tick.LogError
                (
                    "{config.issue:l} {config.step.names} at indices {config.step.indices} in config {config.name}",
                    "Duplicate step names", steps.Select(entry => entry.Item.Name).ToArray(), steps.Select(entry => entry.Index).ToArray(), Wired.FromScope
                );
            }

            return;
        }

        // note: Custom execution can enable disabled steps, so we inspect them all
        // regardless of their current execution settings.
        foreach (var (index, step) in workflow.Steps.Index())
        {
            using var stepScope = logger.BeginScopeWith
            (
                ("config.step.name", step.Name),
                ("config.step.index", index)
            );

            foreach (var spec in stepSpecs)
            {
                spec.LogErrorsIn(step);
            }
        }
    }
}
