using System;
using Aion.Data.Configs;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Specs;

public sealed class StepTimeout(ILogger<StepTimeout> logger) : ISpec<StepConfig>
{
    public void LogErrorsIn(StepConfig step)
    {
        // core: Timeout must be positive or infinite.
        if (step.Timeout <= TimeSpan.Zero && step.Timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            logger.Wired.Tick.LogError
            (
                "{config.step.issue:l} {config.step.timeout} in step {config.step.name} of config {config.name}. Expected a positive or infinite timeout.",
                "Invalid timeout", step.Timeout, Wired.FromScope, Wired.FromScope
            );
        }
    }
}
