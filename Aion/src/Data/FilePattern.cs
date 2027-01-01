using System;
using System.IO;

namespace Aion.Data;

public sealed record FilePattern
{
    public static FilePattern Any { get; } = new("**/*");

    public string Value { get; }

    private FilePattern(string value) => Value = value;

    /// <summary>Identifies one file by its path relative to the repository's home.</summary>
    public static FilePattern Exact(string relativeFilePath)
    {
        if (string.IsNullOrWhiteSpace(relativeFilePath))
        {
            throw new FilePatternWithoutFileName(relativeFilePath);
        }

        if (relativeFilePath.Contains('*'))
        {
            throw new ExactPathContainsWildcards(relativeFilePath);
        }

        var pattern = Parse(relativeFilePath);
        if (Path.IsPathRooted(pattern.Value) || Array.Exists(pattern.Value.Split('/'), segment => segment is "." or ".." or ""))
        {
            throw new ExactPathNotRelative(relativeFilePath);
        }

        return pattern;
    }

    /// <summary>Parses a file pattern.</summary>
    public static FilePattern Parse(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return Any;
        }

        var value = SlashPath.Sanitize(pattern);
        var name = Path.GetFileName(value);
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." or "**")
        {
            throw new FilePatternWithoutFileName(pattern);
        }

        return new FilePattern(value);
    }

    public override string ToString() => Value;
}

public class FilePatternWithoutFileName(string pattern)
    : DataException($"Pattern '{pattern}' must end with a file name or file wildcard.");

public class ExactPathContainsWildcards(string path)
    : DataException($"Exact file path '{path}' must not contain wildcards.");

public class ExactPathNotRelative(string path)
    : DataException($"Exact file path '{path}' must be relative and contain no empty, '.' or '..' segments.");
