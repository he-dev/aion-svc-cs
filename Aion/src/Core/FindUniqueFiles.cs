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

public class FindUniqueFiles
(
    ILogger<FindUniqueFiles> logger,
    IOptions<SchedulerOptions> schedulerOptions
)
{
    /// <summary>Returns files whose extensionless relative names are unique among the matches.</summary>
    public IImmutableList<ConfigFilePath> Where(ConfigFilePattern pattern)
    {
        SlashPath root = Path.Join(schedulerOptions.Value.Repository.Path, "workflows");

        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Baseline, ("file.pattern", pattern.Value)]);
        logger.Wired.Init.LogDebug("Find unique files where {file.pattern} - {activity.event:l}: in {file.root}", Wired.FromScope, Wired.FromScope, root.Value);

        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        matcher.AddIncludePatterns([.. pattern.Include]);
        matcher.AddExcludePatterns([.. pattern.Exclude]);

        var matches = matcher.Execute(new DirectoryInfoWrapper(new DirectoryInfo(root)));
        var groups = matches.Files
            .Select(match => new ConfigFilePath(root, match.Path))
            .OrderBy(file => file.Directory.Value, StringComparer.OrdinalIgnoreCase)
            .ThenBy(file => file.Relative.Value, StringComparer.OrdinalIgnoreCase)
            .GroupBy(file => file.Name.Value, StringComparer.OrdinalIgnoreCase);

        var files = ImmutableList.CreateBuilder<ConfigFilePath>();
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

        logger.Wired.Okay.LogInformation("Find unique files where {file.pattern} - {activity.event:l}: unique={file.count}", Wired.FromScope, Wired.FromScope, files.Count);

        return files.ToImmutable();
    }
}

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

            yield return string.Empty;
        }

        public SlashPath Join(SlashPath other) => Path.Join(path, other);
    }
}

public record ConfigFilePath(SlashPath Root, SlashPath Relative)
{
    public SlashPath Directory => Path.GetDirectoryName(Relative) ?? string.Empty;

    public SlashPath Name => Path.Join(Directory, Path.GetFileNameWithoutExtension(Relative));

    public string Extension => Path.GetExtension(Relative);

    public SlashPath Full => Path.Join(Root, Relative);

    public override string ToString() => Full;

    public static implicit operator string(ConfigFilePath path) => path.ToString();
}

public record ConfigFilePattern
{
    public required string Value { get; init; }
    public required ImmutableArray<string> Include { get; init; }
    public required ImmutableArray<string> Exclude { get; init; }
}

public static class ConfigFilePatternExtensions
{
    private static readonly ImmutableArray<string> WorkflowExtensions = [".json", ".yaml", ".yml"];
    private static readonly ImmutableArray<string> DefaultExtensions = [".json", ".yaml", ".yml"];

    extension(ConfigFilePattern)
    {
        public static ConfigFilePattern ForWorkflows(string? pattern = null)
        {
            var value = string.IsNullOrWhiteSpace(pattern) ? "**/*" : SlashPath.Sanitize(pattern);
            var name = Path.GetFileName(value);
            if (string.IsNullOrWhiteSpace(name) || name is "." or ".." or "**")
            {
                throw new ArgumentException($"Pattern '{pattern}' must end with a file name or file wildcard.", nameof(pattern));
            }

            return new ConfigFilePattern
            {
                Value = value,
                Include = Expand(value, WorkflowExtensions),
                Exclude = Expand($"**/{WorkflowConfigDefault.FileName}", DefaultExtensions)
            };
        }

        /// <summary>Selects <c>.default.*</c> from the workflow's directory up to and including the workflows root.</summary>
        public static ConfigFilePattern ForDefaults(ConfigFilePath workflowPath)
        {
            var patterns =
                workflowPath
                    .Directory
                    .Ancestors()
                    .Select(ancestor => ancestor.Join(WorkflowConfigDefault.FileName))
                    .ToImmutableArray();

            return new ConfigFilePattern
            {
                Value = patterns[0],
                Include = [.. patterns.SelectMany(pattern => Expand(pattern, DefaultExtensions))],
                Exclude = []
            };
        }
    }

    private static ImmutableArray<string> Expand(string pattern, ImmutableArray<string> extensions)
    {
        return extensions.Any(extension => pattern.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            ? [pattern]
            : [.. extensions.Select(extension => pattern + extension)];
    }
}