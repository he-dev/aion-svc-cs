using System.Linq;
using Aion.Data.Configs;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Specs;

public sealed class StepArguments(ILogger<StepArguments> logger) : ISpec<StepConfig>
{
    public void LogErrorsIn(StepConfig step)
    {
        foreach (var (index, argument) in step.Arguments.Index())
        {
            // core: Arguments must not be empty.
            if (string.IsNullOrWhiteSpace(argument))
            {
                logger.Wired.Tick.LogError
                (
                    "{config.step.issue:l} at index {config.step.argument.index} in step {config.step.name} of config {config.name}",
                    "Empty argument", index, Wired.FromScope, Wired.FromScope
                );
            }
        }
    }
}
