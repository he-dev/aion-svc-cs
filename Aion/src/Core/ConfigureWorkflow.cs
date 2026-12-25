using System;
using System.Collections.Generic;
using System.Linq;
using Aion.Data;
using Aion.Data.Configs;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class ConfigureWorkflow
(
    ILogger<ConfigureWorkflow> logger
)
{
    public WorkflowConfig WithSteps(WorkflowConfig workflow, IReadOnlyList<string> stepNames)
    {
        using var about = logger.BeginScopeAbout(Code<ConfigureWorkflow>.WithCaller().Kebab, ActivityStory.Baseline, ("workflow.name", workflow.Name));

        if (stepNames is { Count: 0 })
        {
            logger.Wired.Veto.LogInformation("Customizing workflow {workflow.name} - {activity.event:l}: no custom steps", workflow.Name, Wired.FromScope);
            return workflow;
        }

        var matching = new List<StepConfig>();
        var notFound = new List<string>();

        foreach (var name in stepNames)
        {
            var step = workflow.Steps.SingleOrDefault(step => name.Equals(step.Name, StringComparison.OrdinalIgnoreCase));

            if (step is null)
            {
                notFound.Add(name);
            }
            else
            {
                matching.Add(step with { Index = matching.Count, Enabled = true });
            }
        }

        if (notFound is { Count: > 0 })
        {
            logger.Wired.Halt.LogError("Customize workflow  {workflow.step.name} - {activity.event:l}: some steps are missing = {missing_steps}", workflow.Name, Wired.FromScope, notFound);
            return workflow with
            {
                Enabled = false,
                Steps = []
            };
        }

        logger.Wired.Okay.LogInformation("Customizing workflow {workflow.name} - {activity.event:l}", workflow.Name, Wired.FromScope);

        return workflow with
        {
            Mode = WorkflowMode.Custom,
            Enabled = true,
            Steps = [.. matching]
        };
    }
}
