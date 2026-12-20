using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Aion.Data;
using Aion.Data.Scheduler;
using Aion.Util.Dotnet;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.FileSystemGlobbing.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Util;

public class FindWorkflows
(
    ILogger<FindWorkflows> logger,
    IOptions<SchedulerOptions> schedulerOptions
)
{
    public IImmutableList<WorkflowPath> Where(WorkflowPattern pattern)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Baseline, ("workflow.pattern", pattern.Value)]);
        logger.Wired.Init.LogDebug("Find workflows where {workflow.pattern} - {activity.event:l}", Wired.FromScope, Wired.FromScope);

        // core: Use the home directory as the base path and not the "home/workflows" so that "workflows" is part of the group name. Otherwise, it would be empty.
        var workflowsDirectory = Path.Join(schedulerOptions.Value.Repository.Path, "workflows");

        logger.LogDebug("Find workflows in {scheduler.home}.", workflowsDirectory);

        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        matcher.AddIncludePatterns([.. pattern]);
        matcher.AddExcludePatterns(["**/.default.json", "**/.default.yaml", "**/.default.yml", "loggers/**"]);

        var result = matcher.Execute(new DirectoryInfoWrapper(new DirectoryInfo(workflowsDirectory)));

        var matches =
            result.Files
                .Select(x => x.Path)
                .Select(path => new WorkflowPath(workflowsDirectory.ToSlash(), path.ToSlash()))
                .OrderBy(x => x.Directory, StringComparer.InvariantCultureIgnoreCase)
                .ThenBy(x => x.Relative, StringComparer.InvariantCultureIgnoreCase)
                .ToImmutableList();

        var ambiguous = matches.GroupBy(w => w.Name).ToLookup(g => g.Count() > 1);
        if (ambiguous[true].Any())
        {
            foreach (var workflow in ambiguous[true])
            {
                logger.LogError("Workflow {workflow.name} is ambiguous {workflow.count} times.", workflow.Key, workflow.Count());
            }
        }

        logger.Wired.Okay.LogInformation("Find workflows where {workflow.pattern} - {activity.event:l}: matches={workflow.count}", Wired.FromScope, Wired.FromScope, matches.Count);

        return [.. ambiguous[false].SelectMany(pathGroup => pathGroup)];
    }
}