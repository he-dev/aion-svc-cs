using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Aion.Util.Json;
using Scriban.Runtime;

namespace Aion.Data;

public interface IRenderingModel
{
    /// <summary>Creates a fresh set of globals for one rendering operation.</summary>
    IScriptObject ToScriptObject();
}

/// <summary>Represents the properties available to a template at the current stage of workflow rendering.</summary>
internal sealed record WorkflowRenderingModel2 : IRenderingModel
{
    public required SlashPath RepositoryPath { get; init; }
    public required string RepositoryName { get; init; }

    public required string WorkflowName { get; init; }
    public required WorkflowMode WorkflowMode { get; init; }

    // Variables become visible only after all their templates have been rendered against the constants.
    public ImmutableDictionary<string, JsonValue> WorkflowVariables { get; init; }
        = ImmutableDictionary<string, JsonValue>.Empty;

    public int? StepIndex { get; init; }
    public string? StepName { get; init; }

    public required ActivityTraceId TraceId { get; init; }
    public ActivitySpanId? SpanId { get; init; }

    /// <summary>Creates a fresh Scriban object containing the available template properties.</summary>
    IScriptObject IRenderingModel.ToScriptObject()
    {
        var comparer = StringComparer.InvariantCultureIgnoreCase;
        var workflow = new ScriptObject(comparer)
        {
            ["Name"] = WorkflowName,
            ["Mode"] = WorkflowMode
        };

        foreach (var (name, jsonValue) in WorkflowVariables)
        {
            workflow[name] = jsonValue.ToNative();
        }

        var trace = new ScriptObject(comparer)
        {
            ["Id"] = TraceId.ToHexString()
        };

        var model = new ScriptObject(comparer)
        {
            ["Repository"] = new ScriptObject(comparer)
            {
                ["Path"] = RepositoryPath.Value,
                ["Name"] = RepositoryName
            },
            ["Workflow"] = workflow,
            ["Trace"] = trace
        };

        // Every step has an index, even when it has no name.
        if (StepIndex is { } index)
        {
            trace["SpanId"] = SpanId?.ToHexString()
                ?? throw new InvalidOperationException("Rendering a step requires its span ID.");
            model["Step"] = new ScriptObject(comparer)
            {
                ["Index"] = index,
                ["Name"] = StepName
            };
        }

        return model;
    }
}
