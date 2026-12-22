using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Util.Dotnet;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class LoadWorkflow
(
    ILogger<LoadWorkflow> logger,
    SearchRepository searchRepository,
    LoadFile loadFile,
    ValidateWorkflow validateWorkflow
)
{
    public async Task<WorkflowConfig?> Config(string name)
    {
        return searchRepository.ForWorkflows(WorkflowPattern.Parse(name)) switch
        {
            { Count: 1 } matches => await Config(matches.Single()),
            _ => null
        };
    }

    public async Task<WorkflowConfig?> Config(RepositoryFilePath workflowPath)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal, ("workflow.name", workflowPath.Name)]);

        if (await loadFile.SingleOrNull<WorkflowConfig>(workflowPath) is not { } config)
        {
            logger.Wired.Halt.LogError("Load workflow config {workflow.name} - {activity.event:l}: {activity.branch}", Wired.FromScope, Wired.FromScope, Branch.WhenDoesNotExist);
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
            logger.Wired.Fail.Properties(Branch.WhenInvalid).LogError("Load workflow config {workflow.name} - {activity.event:l}: does not pass validation", Wired.FromScope, Wired.FromScope);
            return null;
        }

        logger.Wired.Okay.Properties(Branch.WhenOkay).LogInformation("Load workflow config {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope);
        return config;
    }

    public async Task<WorkflowConfigDefault> ConfigDefault(RepositoryFilePath workflowPath)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal]);

        var configDefault = WorkflowConfigDefault.Empty;
        foreach (var path in searchRepository.ForDefaults(workflowPath))
        {
            configDefault += await loadFile.SingleOrNull<WorkflowConfigDefault>(path) ?? WorkflowConfigDefault.Empty;
        }

        return
            validateWorkflow.ConfigDefault(configDefault)
                ? configDefault
                : WorkflowConfigDefault.Empty;
    }

    public async Task<JsonObject?> Logger(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return await loadFile.SingleOrNull<JsonObject>(path);
    }

    public static class Branch
    {
        public static ActivityBranch WhenDoesNotExist { get; } = new(nameof(WhenDoesNotExist));
        public static ActivityBranch WhenInvalid { get; } = new(nameof(WhenInvalid));
        public static ActivityBranch WhenOkay { get; } = new(nameof(WhenInvalid));
    }
}