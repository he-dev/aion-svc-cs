using System;
using System.Linq;
using Aion.Data.Configs;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Specs;

public sealed class StepEnvironment(ILogger<StepEnvironment> logger) : ISpec<StepConfig>
{
    public void LogErrorsIn(StepConfig step)
    {
        var environmentNames = step.Environment.Keys.ToLookup(name => name, StringComparer.OrdinalIgnoreCase);
        var environmentNameDuplicates = environmentNames.ToLookup(group => group.Count() > 1);

        // core: Environment variable names must be unique regardless of casing.
        foreach (var names in environmentNameDuplicates[true])
        {
            logger.Wired.Tick.LogError
            (
                "{config.step.issue:l} {config.step.environment.names} in step {config.step.name} of config {config.name}",
                "Duplicate environment variable names", names.ToArray(), Wired.FromScope, Wired.FromScope
            );
        }

        foreach (var (key, value) in step.Environment)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                logger.Wired.Tick.LogError
                (
                    "{config.step.issue:l} for {config.step.environment.name} in step {config.step.name} of config {config.name}",
                    "Empty environment variable value", key, Wired.FromScope, Wired.FromScope
                );
            }
        }
    }
}
