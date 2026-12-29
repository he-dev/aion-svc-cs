using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.FileSystemGlobbing.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class SearchRepository
(
    ILogger<SearchRepository> logger,
    IOptions<SchedulerOptions> schedulerOptions
)
{
    private static readonly ImmutableArray<string> WorkflowExtensions = [".json", ".yaml", ".yml"];

    /// <summary>Returns unambiguous workflows matching the pattern, excluding inherited defaults.</summary>
    public IImmutableList<RepositoryFilePath> ForWorkflows(WorkflowPattern pattern)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<SearchRepository>(), [ActivityStory.Baseline, ("workflow.pattern", pattern.Value)]);
        logger.Wired.Init.LogDebug("Search repository for workflows like {workflow.pattern} - {activity.event:l}", Wired.FromScope, Wired.FromScope);

        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        matcher.AddIncludePatterns([.. Expand(pattern.Value)]);
        matcher.AddExcludePatterns([.. Expand($"**/{WorkflowConfigDefault.FileName}")]);

        return ForWorkflows(matcher);
    }

    /// <summary>Returns files whose extensionless relative names are unique among the matches.</summary>
    /// <remarks>Logs and skips every file in a conflicting group because no format takes precedence.</remarks>
    private IImmutableList<RepositoryFilePath> ForWorkflows(Matcher matcher)
    {
        var root = (SlashPath)Path.Join(schedulerOptions.Value.Repository.Path, "workflows");
        var matches = matcher.Execute(new DirectoryInfoWrapper(new DirectoryInfo(root)));

        // core: Parent directories sort first so closer defaults win when merged in order.
        var groups =
            matches
                .Files
                .Select(match => new RepositoryFilePath(root, match.Path))
                .OrderBy(file => file.Directory.Value, StringComparer.OrdinalIgnoreCase)
                .ThenBy(file => file.Relative.Value, StringComparer.OrdinalIgnoreCase)
                .GroupBy(file => file.Name, StringComparer.OrdinalIgnoreCase);

        var files = ImmutableList.CreateBuilder<RepositoryFilePath>();
        foreach (var group in groups)
        {
            switch (group.Count())
            {
                case 1:
                    files.Add(group.Single());
                    break;
                // core: Too many matches which means the same name has multiple extensions.
                case > 1:
                    logger.Wired.Tick.LogError
                    (
                        "Workflow {workflow.name} has {workflow.count} conflicting files. Ignoring {workflow.conflicts}",
                        group.Key, group.Count(), group.Select(file => file.Relative.Value).ToArray()
                    );
                    break;
            }
        }

        logger.Wired.Okay.LogInformation("Search repository for workflows like {workflow.pattern} - {activity.event:l}: unique-files={workflow.count}", Wired.FromScope, Wired.FromScope, files.Count);

        return files.ToImmutable();
    }

    /// <summary>Returns unambiguous defaults in inheritance order, from the workflows root to the workflow's directory.</summary>
    public IImmutableList<RepositoryFilePath> ForDefaults(SlashPath root)
    {
        // note: Directory is relative to the workflows root, so its ancestors stop there.
        // A recursive glob would also pick up defaults from unrelated branches.
        var patterns =
            root
                .Ancestors()
                .Select(ancestor => ancestor.Join(WorkflowConfigDefault.FileName))
                .ToImmutableArray();

        using var scope = logger.BeginScopeAbout(Code.CallerOf<SearchRepository>(), [ActivityStory.Baseline, ("workflow.pattern", patterns[0].Value)]);

        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        matcher.AddIncludePatterns([.. patterns.SelectMany(pattern => Expand(pattern))]);

        return ForWorkflows(matcher);
    }

    /// <summary>Resolves the lock path by workflow name even when the workflow is temporarily absent during maintenance.</summary>
    public RepositoryFilePath ForDowntime(string workflowName) =>
        new(Path.Join(schedulerOptions.Value.Repository.Path, "workflows"), workflowName + WorkflowDowntime.FileExtension);

    /// <summary>Returns the existing lock files alongside matching workflows.</summary>
    public IImmutableList<RepositoryFilePath> ForDowntimes(WorkflowPattern pattern)
    {
        return
            ForWorkflows(pattern)
                .Select(workflowPath => workflowPath with
                {
                    Relative = Path.ChangeExtension(workflowPath.Relative, WorkflowDowntime.FileExtension)
                })
                .Where(downtimePath => File.Exists(downtimePath.Full))
                .ToImmutableList();
    }

    private static ImmutableArray<string> Expand(string pattern)
    {
        // An explicit extension narrows the search. Asking for invoices.json must not
        // bring invoices.yaml into the ambiguity check.
        return WorkflowExtensions.Any(extension => pattern.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            ? [pattern]
            : [.. WorkflowExtensions.Select(extension => pattern + extension)];
    }
}
