using System;
using Aion.Data.Configs;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Util.Specs;

public sealed class WorkflowCron(ILogger<WorkflowCron> logger) : ISpec<WorkflowConfig>
{
    public void LogErrorsIn(WorkflowConfig workflow)
    {
        if (string.IsNullOrWhiteSpace(workflow.Cron))
        {
            logger.Wired.Tick.LogError
            (
                "{config.issue:l} in config {config.name}",
                "Missing cron expression", Wired.FromScope
            );
            return;
        }

        try
        {
            _ = CronExpression.Parse(workflow.Cron);
        }
        catch (Exception)
        {
            logger.Wired.Tick.LogError
            (
                "{config.issue:l} {config.cron} in config {config.name}",
                "Invalid cron expression", workflow.Cron, Wired.FromScope
            );
        }
    }
}
