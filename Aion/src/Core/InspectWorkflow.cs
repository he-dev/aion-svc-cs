using System;
using System.Collections.Generic;
using System.Reactive.Linq;
using Aion.Data.Configs;
using Aion.Util.Serilog;
using Aion.Util.Specs;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Util;
using Wiretap.Util;

namespace Aion.Core;

public class InspectWorkflow
(
    ILogger<InspectWorkflow> logger,
    ObservableSink observableSink,
    IEnumerable<ISpec<WorkflowConfig>> configSpecs,
    IEnumerable<ISpec<WorkflowConfigDefault>> defaultSpecs
)
{
    public int Statically(WorkflowConfig workflow)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<InspectWorkflow>(),
        [
            ActivityStory.Baseline,
            ("config.name", workflow.Name)
        ]);

        using var unsubscribe =
            observableSink
                .ForCurrentTrace()
                .Where(e => e.ScalarExists("config.issue"))
                .SubscribeBuffer(out var errors);

        foreach (var spec in configSpecs)
        {
            spec.LogErrorsIn(workflow);
        }

        if (errors.Count > 0)
        {
            logger.Wired.Okay.LogError
            (
                "Inspect workflow config {config.name} - {activity.event:l}: issues={config.issue_count}",
                Wired.FromScope, Wired.FromScope, errors.Count
            );
        }
        else
        {
            logger.Wired.Okay.LogInformation
            (
                "Inspect workflow config {config.name} - {activity.event:l}: issues={config.issue_count}",
                Wired.FromScope, Wired.FromScope, errors.Count
            );
        }

        return errors.Count;
    }

    public int Statically(WorkflowConfigDefault defaults)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<InspectWorkflow>(),
        [
            ActivityStory.Baseline,
            ("config.name", defaults.Name)
        ]);

        using var unsubscribe =
            observableSink
                .ForCurrentTrace()
                .Where(e => e.ScalarExists("config.issue"))
                .SubscribeBuffer(out var errors);

        foreach (var spec in defaultSpecs)
        {
            spec.LogErrorsIn(defaults);
        }

        if (errors.Count > 0)
        {
            logger.Wired.Okay.LogError
            (
                "Inspect workflow defaults {config.name} - {activity.event:l}: issues={config.issue_count}",
                Wired.FromScope, Wired.FromScope, errors.Count
            );
        }
        else
        {
            logger.Wired.Okay.LogInformation
            (
                "Inspect workflow defaults {config.name} - {activity.event:l}: issues={config.issue_count}",
                Wired.FromScope, Wired.FromScope, errors.Count
            );
        }

        return errors.Count;
    }
}
