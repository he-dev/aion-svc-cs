using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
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
    public IImmutableList<RepositoryFilePath> ForWorkflows(string? pattern = null)
    {
        var value = string.IsNullOrWhiteSpace(pattern) ? "**/*" : SlashPath.Sanitize(pattern);
        var name = Path.GetFileName(value);
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." or "**")
        {
            throw new ArgumentException($"Pattern '{pattern}' must end with a file name or file wildcard.", nameof(pattern));
        }

        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Baseline, ("workflow.pattern", value)]);

        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        matcher.AddIncludePatterns([.. Expand(value)]);
        matcher.AddExcludePatterns([.. Expand($"**/{WorkflowConfigDefault.FileName}")]);

        return ForWorkflows(matcher);
    }

    /// <summary>Returns files whose extensionless relative names are unique among the matches.</summary>
    /// <remarks>Logs and skips every file in a conflicting group because no format takes precedence.</remarks>
    private IImmutableList<RepositoryFilePath> ForWorkflows(Matcher matcher)
    {
        SlashPath root = Path.Join(schedulerOptions.Value.Repository.Path, "workflows");
        logger.Wired.Init.LogDebug("Find unique files where {workflow.pattern} - {activity.event:l}: in {file.root}", Wired.FromScope, Wired.FromScope, root.Value);

        var matches = matcher.Execute(new DirectoryInfoWrapper(new DirectoryInfo(root)));

        // note: Sorting by directory puts parents before their descendants.
        // note: The default configs make use of it to merge them in such a way that the last one (closest to the workflow) wins.
        var groups =
            matches
                .Files
                .Select(match => new RepositoryFilePath(root, match.Path))
                .OrderBy(file => file.Directory.Value, StringComparer.OrdinalIgnoreCase)
                .ThenBy(file => file.Relative.Value, StringComparer.OrdinalIgnoreCase)
                .GroupBy(file => file.Name.Value, StringComparer.OrdinalIgnoreCase);

        var files = ImmutableList.CreateBuilder<RepositoryFilePath>();
        foreach (var group in groups)
        {
            if (group.Count() == 1)
            {
                files.Add(group.Single());
            }
            else
            {
                logger.Wired.Tick.LogError("File {file.name} is ambiguous. Ignoring {file.conflicts}.", group.Key, group.Select(file => file.Relative.Value).ToArray());
            }
        }

        logger.Wired.Okay.LogInformation("Find unique files where {workflow.pattern} - {activity.event:l}: unique={file.count}", Wired.FromScope, Wired.FromScope, files.Count);

        return files.ToImmutable();
    }

    /// <summary>Returns unambiguous defaults in inheritance order, from the workflows root to the workflow's directory.</summary>
    public IImmutableList<RepositoryFilePath> ForDefaults(RepositoryFilePath workflow)
    {
        // Directory is relative to the workflows root, so its ancestors stop there.
        // A recursive glob would also pick up defaults from unrelated branches.
        var patterns =
            workflow
                .Directory
                .Ancestors()
                .Select(ancestor => ancestor.Join(WorkflowConfigDefault.FileName))
                .ToImmutableArray();

        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Baseline, ("workflow.pattern", patterns[0].Value)]);

        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        matcher.AddIncludePatterns([.. patterns.SelectMany(pattern => Expand(pattern))]);

        return ForWorkflows(matcher);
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

/// <summary>Represents a path with forward slashes.</summary>
/// <remarks>This makes Windows paths stay readable in JSON logs without escaping.</remarks>
public readonly record struct SlashPath
{
    public SlashPath(string value) => Value = Sanitize(value);

    public string Value { get; }

    public static string Sanitize(string value) => value.Replace('\\', '/');

    public override string ToString() => Value;

    public static implicit operator SlashPath(string value) => new(value);

    public static implicit operator string(SlashPath path) => path.Value;
}

public static class SlashPathExtensions
{
    extension(SlashPath path)
    {
        /// <summary>Enumerates the relative directory and its parents up to the empty root path.</summary>
        public IEnumerable<SlashPath> Ancestors()
        {
            var directory = path.Value.TrimEnd('/');

            while (directory.Length > 0)
            {
                yield return directory;

                var index = directory.LastIndexOf('/');
                directory = index < 0 ? string.Empty : directory[..index];
            }

            // core: Always return the empty path too to search the root.
            yield return string.Empty;
        }

        public SlashPath Join(SlashPath other) => Path.Join(path, other);
    }
}

public record RepositoryFilePath(SlashPath Root, SlashPath Relative)
{
    public SlashPath Directory => Path.GetDirectoryName(Relative) ?? string.Empty;

    /// <summary>Identifies a configuration by directory and basename, regardless of file format.</summary>
    public SlashPath Name => Path.Join(Directory, Path.GetFileNameWithoutExtension(Relative));

    public string Extension => Path.GetExtension(Relative);

    public SlashPath Full => Path.Join(Root, Relative);

    public override string ToString() => Full;

    public static implicit operator string(RepositoryFilePath path) => path.ToString();
}