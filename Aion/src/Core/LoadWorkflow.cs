using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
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

    public async Task<WorkflowConfig?> Config(RepositoryFilePath workflowFilePath)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<LoadWorkflow>(), [ActivityStory.Internal, ("workflow.name", workflowFilePath.Name)]);

        if (await loadFile.FromRepositoryOrDefault<WorkflowConfig>(workflowFilePath) is not { } config)
        {
            logger.Wired.Halt.LogError("Loading workflow config {workflow.name} - {activity.event:l}: is null", Wired.FromScope, Wired.FromScope);
            return null;
        }

        try
        {
            config = config with
            {
                Name = workflowFilePath.Name,
                Steps =
                [
                    ..
                    from t in config.Steps.Select((step, index) => (step, index))
                    select t.step with
                    {
                        Index = t.index,
                        Environment = t.step.Environment ?? ImmutableDictionary<string, string>.Empty
                    }
                ]
            };

            if (inspectWorkflow.Statically(config) is var count and > 0)
            {
                logger.Wired.Halt.LogError("Load workflow config {file.path} - {activity.event:l}: violates {workflow.issue_count} rules", workflowFilePath.Relative.Value, Wired.FromScope, count);
                return null;
            }

            if (await ConfigDefault(workflowFilePath) is not { } configDefault)
            {
                logger.Wired.Halt.LogError("Load workflow config {workflow.name} - {activity.event:l}: invalid defaults", Wired.FromScope, Wired.FromScope);
                return null;
            }

            // core: Apply config defaults.
            config = config with
            {
                Variables = configDefault.Variables.SetItems(config.Variables),
                Logger = config.Logger ?? configDefault.Logger
            };

            logger.Wired.Okay.LogInformation("Load workflow config {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope);
            return config;
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load workflow config {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope);
        }

        return null;
    }

    public async Task<WorkflowConfigDefault?> ConfigDefault(RepositoryFilePath workflowFilePath)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<LoadWorkflow>(), [ActivityStory.Internal]);

        var configDefault = WorkflowConfigDefault.Empty;
        foreach (var path in searchRepository.ForDefaults(workflowFilePath.Directory))
        {
            if (await loadFile.FromRepositoryOrDefault<WorkflowConfigDefault>(path) is not { } defaults)
            {
                logger.Wired.Halt.LogError("Load workflow defaults {file.path} - {activity.event:l}: could not load file", path.Relative.Value, Wired.FromScope);
                return null;
            }

            // A closer override must never conceal an error in an ancestor.
            if (inspectWorkflow.Statically(defaults) is var count and > 0)
            {
                logger.Wired.Fail.LogError("Load workflow defaults {file.path} - {activity.event:l}: violates {workflow.issue_count} rules", path.Relative.Value, Wired.FromScope, count);
                return null;
            }

            configDefault += defaults;
        }

        logger.Wired.Okay.LogInformation("Load workflow defaults - {activity.event:l}", Wired.FromScope);
        return configDefault;
    }
}