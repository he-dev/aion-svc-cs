using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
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
    RenderTemplate renderTemplate
)
{
    /// <summary>Resolves the optional logger reference and renders its configuration for this execution.</summary>
    public async Task<string?> LoggerConfiguration(WorkflowConfig workflow)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<RenderWorkflow>(), [ActivityStory.Internal]);
        if (workflow.Logger is null)
        {
            logger.Wired.Veto.LogDebug("Render workflow logger - {activity.event:l}: no logger configured.", Wired.FromScope);
            return null;
        }

        try
        {
            var repository = schedulerOptions.Value.Repository;
            var model = WorkflowRenderingModel.From(repository, workflow);
            var name = renderTemplate.String(workflow.Logger, model);
            if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || SlashPath.Sanitize(name).Split('/').Contains(".."))
            {
                logger.Wired.Veto.LogError("Render workflow logger {logger.name} - {activity.event:l}: invalid name", name, Wired.FromScope);
                return null;
            }

            SlashPath path = Path.Join(repository.Path, "loggers", $"{name}.json");
            var template = await File.ReadAllTextAsync(path);
            var configuration = renderTemplate.String(template, model);
            logger.Wired.Okay.LogDebug("Render workflow logger {logger.name} - {activity.event:l}", name, Wired.FromScope);
            return configuration;
        }
        catch (RenderTemplateException)
        {
            logger.Wired.Halt.LogError("Render workflow logger - {activity.event:l}: template rendering failed", Wired.FromScope);
            return null;
        }
        catch (Exception e)
        {
            // A broken supplementary logger must leave the workflow executable.
            logger.Wired.Fail.LogError(e, "Render workflow logger - {activity.event:l}", Wired.FromScope);
            return null;
        }
    }

    /// <summary>Renders the enabled step within its execution activity.</summary>
    public StepConfig Step(WorkflowConfig workflow, StepConfig step)
    {
        var model = WorkflowRenderingModel.From(schedulerOptions.Value.Repository, workflow, step);

        return step with
        {
            FileName = renderTemplate.String(step.FileName, model),
            Arguments = [.. step.Arguments.Select(argument => renderTemplate.String(argument, model).Trim())],
            Environment = step.Environment.ToImmutableDictionary
            (
                variable => variable.Key,
                variable => renderTemplate.String(variable.Value, model),
                step.Environment.KeyComparer
            )
        };
    }
}
