using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
using Aion.Util.Json;
using Aion.Util.Scriban;
using Aion.Util.Serilog;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class RenderWorkflow
(
    ILogger<RenderWorkflow> logger,
    IOptions<SchedulerOptions> schedulerOptions,
    LoadFile loadFile
)
{
    /// <summary>Renders workflow variables and resolves the optional logger for the current execution.</summary>
    public async Task<WorkflowConfig> Config(WorkflowConfig workflow)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal, ("workflow.name", workflow.Name)]);
        try
        {
            // Variables see only constants so their declaration order never affects the result.
            var constants = Constants(workflow).ToScriptObject();
            var variables = workflow.Variables.ToImmutableDictionary
            (
                variable => variable.Key,
                variable => variable.Value.TryGetValue<string>(out var template)
                    ? JsonValue.Create(RenderTemplate.String(template, constants))!
                    : variable.Value,
                workflow.Variables.KeyComparer
            );

            workflow = workflow with { Variables = variables };
            var configuration = workflow.Logger is null ? null : await Logger(workflow);

            logger.Wired.Okay.LogDebug("Render workflow {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope);
            return workflow with { Logger = configuration };
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Render workflow {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope);
            throw;
        }
    }

    /// <summary>Renders a step inside its execution activity using the previously rendered workflow variables.</summary>
    public StepConfig Step(WorkflowConfig workflow, StepConfig step)
    {
        // The external process must correlate with the step's span.
        var scriptObject = Variables(workflow)
            .Append(TemplateVariable.Trace("SpanId", Activity.Current!.SpanId.ToHexString()))
            .Append(TemplateVariable.Step("Index", step.Index))
            .Append(TemplateVariable.Step("Name", step.Name))
            .ToScriptObject();

        return step with
        {
            FileName = RenderTemplate.String(step.FileName, scriptObject),
            Arguments = [.. step.Arguments.Select(argument => RenderTemplate.String(argument, scriptObject).Trim())],
            Environment = step.Environment.ToImmutableDictionary
            (
                variable => variable.Key,
                variable => RenderTemplate.String(variable.Value, scriptObject),
                step.Environment.KeyComparer
            )
        };
    }

    private async Task<JsonObject?> Logger(WorkflowConfig workflow)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal]);
        try
        {
            var scriptObject = Variables(workflow).ToScriptObject();
            var name = RenderTemplate.String(workflow.Logger!.GetValue<string>(), scriptObject);
            if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || SlashPath.Sanitize(name).Split('/').Contains(".."))
            {
                logger.Wired.Veto.LogError("Render workflow logger {logger.name} - {activity.event:l}: invalid name", name, Wired.FromScope);
                return null;
            }

            SlashPath path = Path.Join(schedulerOptions.Value.Repository.Path, "loggers", $"{name}.json");
            if (await loadFile.FromOrDefault<JsonObject>(path) is not { } document)
            {
                logger.Wired.Halt.LogError("Render workflow logger {logger.path} - {activity.event:l}: could not load file", path.Value, Wired.FromScope);
                return null;
            }

            if (document["Serilog"] is not JsonObject serilog)
            {
                logger.Wired.Halt.LogError("Render workflow logger {logger.path} - {activity.event:l}: missing Serilog object", path.Value, Wired.FromScope);
                return null;
            }

            var configuration = serilog.MapFilePaths(template => RenderTemplate.String(template, scriptObject));
            logger.Wired.Okay.LogDebug("Render workflow logger {logger.name} - {activity.event:l}", name, Wired.FromScope);
            return configuration;
        }
        catch (Exception e)
        {
            // A broken supplementary logger must leave the workflow executable.
            logger.Wired.Fail.LogError(e, "Render workflow logger - {activity.event:l}", Wired.FromScope);
            return null;
        }
    }

    private IEnumerable<TemplateVariable> Constants(WorkflowConfig workflow)
    {
        var repository = schedulerOptions.Value.Repository;
        yield return TemplateVariable.Repository("Path", SlashPath.Sanitize(repository.Path));
        yield return TemplateVariable.Repository("Name", repository.Name);
        yield return TemplateVariable.Workflow("Name", workflow.Name);
        yield return TemplateVariable.Workflow("Mode", workflow.Mode);
        yield return TemplateVariable.Trace("Id", Activity.Current!.TraceId.ToHexString());
    }

    private IEnumerable<TemplateVariable> Variables(WorkflowConfig workflow)
    {
        foreach (var constant in Constants(workflow))
        {
            yield return constant;
        }

        foreach (var (name, jsonValue) in workflow.Variables)
        {
            yield return TemplateVariable.Workflow(name, jsonValue.ToNative());
        }
    }
}
