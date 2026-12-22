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
    InspectWorkflow inspectWorkflow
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
        using var scope = logger.BeginScopeAbout(Code<LoadWorkflow>.WithCaller().Kebab, [ActivityStory.Internal, ("workflow.name", workflowPath.Name)]);

        if (await loadFile.FromOrDefault<WorkflowConfig>(workflowPath) is not { } config)
        {
            logger.Wired.Halt.LogError("Loading workflow config {workflow.name} - {activity.event:l}: is null", Wired.FromScope, Wired.FromScope);
            return null;
        }

        try
        {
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

            if (inspectWorkflow.Statically(config) is var count and > 0)
            {
                logger.Wired.Fail.LogError("Load workflow config {workflow.name} - {activity.event:l}: violates {workflow.issue_count} rules", Wired.FromScope, Wired.FromScope, count);
            }
            else
            {
                logger.Wired.Okay.LogInformation("Load workflow config {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope);
                return config;
            }
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load workflow config {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope);
        }

        return null;
    }

    public async Task<WorkflowConfigDefault> ConfigDefault(RepositoryFilePath workflowPath)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal]);

        var configDefault = WorkflowConfigDefault.Empty;
        foreach (var path in searchRepository.ForDefaults(workflowPath))
        {
            configDefault += await loadFile.FromOrDefault<WorkflowConfigDefault>(path) ?? WorkflowConfigDefault.Empty;
        }

        return
            inspectWorkflow.Statically(configDefault) is var count and > 0
                ? WorkflowConfigDefault.Empty
                : configDefault;
    }

    public async Task<JsonObject?> Logger(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return await loadFile.FromOrDefault<JsonObject>(path);
    }
}