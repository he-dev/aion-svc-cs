using System;
using System.Collections.Generic;
using System.Reactive.Linq;
using Aion.Core.Specs;
using Aion.Data.Configs;
using Aion.Util.Serilog;
using Microsoft.Extensions.Logging;
using Serilog.Events;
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
                .Where(e => e.Level >= LogEventLevel.Error)
                .SubscribeBuffer(out var errors);

        foreach (var spec in configSpecs)
        {
            spec.LogErrorsIn(workflow);
        }

        logger.Wired.Okay.LogInformation
        (
            "Inspect workflow config {config.name} - {activity.event:l}: issues={config.issue_count}",
            Wired.FromScope, Wired.FromScope, errors.Count
        );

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
                .Where(e => e.Level >= LogEventLevel.Error)
                .SubscribeBuffer(out var errors);

        foreach (var spec in defaultSpecs)
        {
            spec.LogErrorsIn(defaults);
        }

        logger.Wired.Okay.LogInformation
        (
            "Inspect workflow defaults {config.name} - {activity.event:l}: issues={config.issue_count}",
            Wired.FromScope, Wired.FromScope, errors.Count
        );

        return errors.Count;
    }
}
