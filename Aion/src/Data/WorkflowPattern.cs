using System;
using System.IO;

namespace Aion.Data;

public sealed record WorkflowPattern
{
    public static WorkflowPattern Any { get; } = new("**/*");

    public string Value { get; }

    private WorkflowPattern(string value) => Value = value;

    /// <summary>Normalizes a file pattern and treats omitted or blank patterns as a request for all workflows.</summary>
    public static WorkflowPattern Parse(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return Any;
        }

        var value = SlashPath.Sanitize(pattern);
        var name = Path.GetFileName(value);
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." or "**")
        {
            throw new ArgumentException($"Pattern '{pattern}' must end with a file name or file wildcard.", nameof(pattern));
        }

        return new WorkflowPattern(value);
    }

    public override string ToString() => Value;
}
