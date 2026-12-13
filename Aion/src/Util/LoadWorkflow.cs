using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Util.Dotnet;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Util;

public class LoadWorkflow
(
    ILogger<LoadWorkflow> logger,
    FindWorkflows findWorkflows,
    ValidateWorkflow validateWorkflow
)
{
    private static readonly IImmutableList<string> Extensions = [".json", ".yaml", ".yml"];

    public async Task<WorkflowConfig?> Config(string name)
    {
        return findWorkflows.Where(name) switch
        {
            { Count: 0 } => null,
            { Count: 1 } matches => await Config(matches.Single()),
            _ => null
        };
    }

    // core: In case the config specifies explicit nulls, fallback to empty collections.
    [SuppressMessage("ReSharper", "NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract")]
    public async Task<WorkflowConfig?> Config(WorkflowPath workflowPath)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal]);

        // todo: WorkflowPath should keep an eye on this itself!
        var extension = Path.GetExtension(workflowPath).ToLowerInvariant();
        if (!Extensions.Contains(extension))
        {
            logger.With.Last.LogError("Workflow config {workflow.name} has an invalid extension: {workflow.file.extension}.", workflowPath.Name, extension);
            return null;
        }

        if (!File.Exists(workflowPath))
        {
            logger.With.Properties(Branch.WhenDoesNotExist).LogError("Load workflow config {workflow.name} - {@activity.toast:l}: does not exist.", workflowPath.Name, ActivityToast.Veto);
            return null;
        }

        var configs = await Task.WhenAll
        (
            FromJsonOrNull<WorkflowConfig>(workflowPath),
            FromYamlOrNull<WorkflowConfig>(workflowPath)
        );

        // core: There can be only one file.
        if (configs.SingleOrDefault(x => x is not null) is not { } config)
        {
            logger.With.Properties(Branch.WhenDoesNotLoad).LogError("Load workflow config {workflow.name} - {@activity.toast:l}: null or empty.", workflowPath.Name, ActivityToast.Veto);
            return null;
        }

        config = config with
        {
            Name = workflowPath.Name,
            Variables = config.Variables ?? new Dictionary<string, string>(),
            Steps =
            [
                ..
                from t in config.Steps.Select((step, index) => (step, index))
                select t.step with
                {
                    Index = t.index,
                    Arguments = t.step.Arguments ?? [],
                    Environment = t.step.Environment ?? new Dictionary<string, string>()
                }
            ]
        };

        var configDefault = await ConfigDefault(workflowPath);

        // core: Apply config defaults.
        config = config with
        {
            Variables = configDefault.Variables.Concat(config.Variables).LastValueWins(StringComparer.OrdinalIgnoreCase).ToDictionary(),
            Logger = config.Logger ?? configDefault.Logger
        };

        if (!validateWorkflow.Config(config))
        {
            logger.With.Properties(Branch.WhenInvalid).LogError("Load workflow config {workflow.name} - {@activity.toast:l}: does not pass validation", workflowPath.Name, ActivityToast.Fail);
            return null;
        }

        logger.With.Properties(Branch.WhenOkay).LogInformation("Load workflow config {workflow.name} - {@activity.toast:l}", workflowPath.Name, ActivityToast.Okay);
        return config;
    }

    public async Task<WorkflowConfigDefault> ConfigDefault(WorkflowPath workflowPath)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal]);

        var configDefault = WorkflowConfigDefault.Empty;
        var rootDepth = Path.GetFullPath(workflowPath.Root).Depth();
        var directory = Path.GetDirectoryName(workflowPath)!;
        do
        {
            var configPaths =
                Extensions
                    .Select(ext => Path.Join(directory, $"{WorkflowConfigDefault.FileName}{ext}"))
                    .Where(File.Exists)
                    .ToList();

            switch (configPaths)
            {
                case { Count: 0 }:
                    logger.LogDebug("Load workflow config default {workflow.config.name} - nope: does not exist.");
                    break;

                case { Count: 1 }:
                    var results = await Task.WhenAll
                    (
                        FromJsonOrNull<WorkflowConfigDefault>(configPaths[0]),
                        FromYamlOrNull<WorkflowConfigDefault>(configPaths[0])
                    );
                    // note: There can only be one file, at this point.
                    configDefault += results.Single(x => x is not null)!;
                    break;

                // note: Too many files.
                default:
                    logger.With.Properties(Branch.WhenAmbiguous).LogError("Load workflow config default {workflow.config.name} - nope: ambiguous. Only one file extension is supported.");
                    break;
            }

            directory = Path.GetDirectoryName(directory)!;

            // core: Stop searching when we reach the root directory.
        } while (directory.Depth() >= rootDepth);

        return
            validateWorkflow.ConfigDefault(configDefault)
                ? configDefault
                : WorkflowConfigDefault.Empty;
    }

    public async Task<JsonObject?> Logger(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return await FromJsonOrNull<JsonObject>(path);
    }

    private async Task<T?> FromJsonOrNull<T>(string path) where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            // core: This extension is supported.
            case ".json":
                if (!Path.Exists(path))
                {
                    logger.With.Last.LogError("Load JSON from {path} - veto: does not exist.", path);
                    return null;
                }

                break;
            default:
                logger.With.Last.LogDebug("Load JSON from {path} - veto: unsupported extension.", path);
                return null;
        }


        try
        {
            await using var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return await JsonSerializer.DeserializeAsync<T>(fileStream, new JsonSerializerOptions
            {
                ReadCommentHandling = JsonCommentHandling.Skip,
                PropertyNameCaseInsensitive = true,
                AllowTrailingCommas = true,
                Converters =
                {
                    new JsonStringEnumConverter()
                }
            });
        }
        catch (Exception e)
        {
            logger.LogError(e, "Load JSON from {path} - yuck: cannot digest it.", path);
            return null;
        }
    }

    private async Task<T?> FromYamlOrNull<T>(string path) where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            // core: This extension is supported.
            case ".yaml" or ".yml":
                if (!Path.Exists(path))
                {
                    logger.With.Last.LogError("Load YAML from {path} - veto: does not exist.", path);
                    return null;
                }

                break;
            default:
                logger.With.Last.LogDebug("Load YAML from {path} - veto: unsupported extension.", path);
                return null;
        }

        try
        {
            var contents = await File.ReadAllTextAsync(path);
            var deserializer =
                new YamlDotNet
                        .Serialization
                        .DeserializerBuilder()
                    .WithCaseInsensitivePropertyMatching()
                    .Build();
            return deserializer.Deserialize<T>(contents);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Load YAML {path} - yuck: cannot digest it.", path);
            return null;
        }
    }

    public static class Branch
    {
        public static ActivityBranch WhenDoesNotExist { get; } = new(nameof(WhenDoesNotExist));
        public static ActivityBranch WhenDoesNotLoad { get; } = new(nameof(WhenDoesNotLoad));
        public static ActivityBranch WhenInvalid { get; } = new(nameof(WhenInvalid));
        public static ActivityBranch WhenAmbiguous { get; } = new(nameof(WhenInvalid));
        public static ActivityBranch WhenOkay { get; } = new(nameof(WhenInvalid));
    }
}