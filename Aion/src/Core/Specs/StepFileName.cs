using Aion.Data.Configs;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Specs;

public sealed class StepFileName(ILogger<StepFileName> logger) : ISpec<StepConfig>
{
    public void LogErrorsIn(StepConfig step)
    {
        // core: File name must not be empty.
        if (string.IsNullOrWhiteSpace(step.FileName))
        {
            logger.Wired.Tick.LogError
            (
                "{config.step.issue:l} in step {config.step.name} of config {config.name}",
                "Missing file name", Wired.FromScope, Wired.FromScope
            );
        }
    }
}
