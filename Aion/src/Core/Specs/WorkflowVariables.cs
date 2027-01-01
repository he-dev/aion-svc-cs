using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Nodes;
using Aion.Data.Configs;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Specs;

public sealed class WorkflowVariables(ILogger<WorkflowVariables> logger)
    : ISpec<WorkflowConfig>, ISpec<WorkflowConfigDefault>
{
    private static readonly string[] ReservedNames = ["Name", "Mode"];

    public void LogErrorsIn(WorkflowConfig workflow) => LogErrorsIn(workflow.Variables);

    public void LogErrorsIn(WorkflowConfigDefault defaults) => LogErrorsIn(defaults.Variables);

    private void LogErrorsIn(ImmutableDictionary<string, JsonValue> variables)
    {
        var variableNames = variables.Keys.ToLookup(name => name, StringComparer.OrdinalIgnoreCase);
        var variableNameDuplicates = variableNames.ToLookup(group => group.Count() > 1);

        // core: Variable names must be unique regardless of casing.
        foreach (var names in variableNameDuplicates[true])
        {
            logger.Wired.Tick.LogError
            (
                "{config.issue:l} {config.variable.names} in config {config.name}",
                "Duplicate variable names", names.ToArray(), Wired.FromScope
            );
        }

        foreach (var name in ReservedNames)
        {
            // core: Variable names must not be the reserved ones.
            if (variableNames.Contains(name))
            {
                logger.Wired.Tick.LogError
                (
                    "{config.issue:l} {config.variable.name} in config {config.name}",
                    "Reserved variable name", name, Wired.FromScope
                );
            }
        }

        foreach (var (key, value) in variables)
        {
            // core: Variable values must not be empty.
            if (value is null || value.TryGetValue<string>(out var text) && string.IsNullOrWhiteSpace(text))
            {
                logger.Wired.Tick.LogError
                (
                    "{config.issue:l} for {config.variable.name} in config {config.name}",
                    "Empty variable value", key, Wired.FromScope
                );
            }
        }
    }
}
