using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using Aion.Data;
using Microsoft.Extensions.Logging;
using Wiretap.Core;

namespace Aion.Core.Downtimes;

public class SetDowntime
(
    ILogger<SetDowntime> logger,
    SearchRepository searchRepository
)
{
    public async Task<IImmutableList<StartDowntimeResult>> Now(WorkflowPattern workflowPattern, WorkflowDowntime downtime)
    {
        using var scope = logger.BeginScopeWith(("workflow.pattern", workflowPattern.Value));
        try
        {
            var workflowPaths = new List<StartDowntimeResult>();
            foreach (var workflowPath in searchRepository.ForWorkflows(workflowPattern))
            {
                try
                {
                    await downtime.ToFile(workflowPath);
                    workflowPaths.Add(new StartDowntimeResult(workflowPath));
                    logger.LogInformation("Workflow '{WorkflowPath}' has been locked for {Duration} starting at {StartsOnUtc} (UTC)", workflowPath, downtime.Duration, downtime.StartsOnUtc);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Unable to lock '{WorkflowPath}'", workflowPath);
                    workflowPaths.Add(new StartDowntimeResult(workflowPath) { Exception = ex });
                }
            }

            return [.. workflowPaths];
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unable to lock '{WorkflowPattern}'", workflowPattern);
            //return Problem(detail: ex.ToString(), statusCode: 500);
            throw;
        }
    }
}

public record StartDowntimeResult(RepositoryFilePath WorkflowFilePath)
{
    public Exception? Exception { get; init; }
}