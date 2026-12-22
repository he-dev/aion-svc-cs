using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using Aion.Data;
using Microsoft.Extensions.Logging;
using Wiretap.Core;

namespace Aion.Core.Downtimes;

public class GetDowntimes
(
    ILogger<GetDowntimes> logger,
    SearchRepository searchRepository
)
{
    public async Task<ImmutableList<WorkflowDowntime>> Where(WorkflowPattern workflowPattern)
    {
        using var scope = logger.BeginScopeWith(("workflow.pattern", workflowPattern.Value));

        var workflowDowntimes = new List<WorkflowDowntime>();

        foreach (var workflowPath in searchRepository.ForWorkflows(workflowPattern))
        {
            try
            {
                if (await WorkflowDowntime.FromFile(workflowPath) is { } lockFile)
                {
                    workflowDowntimes.Add(lockFile);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unable to load lock file '{LockFileName}'.", workflowPath);
            }
        }

        return workflowDowntimes.ToImmutableList();
    }
}