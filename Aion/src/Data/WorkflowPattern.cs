using System;
using System.IO;

namespace Aion.Data;

public sealed record WorkflowPattern
{
    public static WorkflowPattern Any { get; } = new("**/*");

    public string Value { get; }

    private WorkflowPattern(string value) => Value = value;

    /// <summary>Identifies one workflow by its path relative to the workflows directory.</summary>
    public static WorkflowPattern Exact(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new WorkflowPatternMustSpecifyFileName(path);
        }

        if (path.Contains('*'))
        {
            throw new WorkflowPatternMustNotContainWildcards(path);
        }

        var pattern = Parse(path);
        if (Path.IsPathRooted(pattern.Value) || Array.Exists(pattern.Value.Split('/'), segment => segment is "." or ".." or ""))
        {
            throw new WorkflowPatternMustSpecifyRelativePath(path);
        }

        return pattern;
    }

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
            throw new WorkflowPatternMustSpecifyFileName(pattern);
        }

        return new WorkflowPattern(value);
    }

    public override string ToString() => Value;
}

public class WorkflowPatternMustSpecifyFileName(string pattern)
    : DataConstraintException($"Pattern '{pattern}' must end with a file name or file wildcard.");

public class WorkflowPatternMustNotContainWildcards(string path)
    : DataConstraintException($"Workflow path '{path}' must not contain wildcards.");

public class WorkflowPatternMustSpecifyRelativePath(string path)
    : DataConstraintException($"Workflow path '{path}' must be relative and contain no empty, '.' or '..' segments.");
