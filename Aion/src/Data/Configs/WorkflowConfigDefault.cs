using System;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Aion.Data.Configs;

// core: This type is deserialized from .default.[json|yaml]
public record WorkflowConfigDefault
{
    public static string FileName => ".default";

    [JsonIgnore]
    public string Name { get; init; } = null!;

    public ImmutableDictionary<string, JsonValue> Variables
    {
        get => field ?? ImmutableDictionary<string, JsonValue>.Empty;
        init;
    }

    public string? Logger { get; init; }

    // Keep distinct spellings visible during inspection. Only inheritance is case-insensitive.
    public static WorkflowConfigDefault Empty { get; } = new()
    {
        Variables = ImmutableDictionary.Create<string, JsonValue>(StringComparer.OrdinalIgnoreCase)
    };

    public static WorkflowConfigDefault operator +(WorkflowConfigDefault left, WorkflowConfigDefault right)
    {
        return new WorkflowConfigDefault
        {
            Variables = left.Variables.SetItems(right.Variables),
            Logger = right.Logger ?? left.Logger
        };
    }
}
