using System.Collections.Generic;
using System.IO;

namespace Aion.Data;

/// <summary>Represents a path with forward slashes.</summary>
/// <remarks>This makes Windows paths stay readable in JSON logs without escaping.</remarks>
public readonly record struct SlashPath
{
    public SlashPath(string value) => Value = Sanitize(value);

    public string Value { get; }

    public static string Sanitize(string value) => value.Replace('\\', '/');

    public override string ToString() => Value;

    public static implicit operator SlashPath(string value) => new(value);

    public static implicit operator string(SlashPath path) => path.Value;
}

public static class SlashPathExtensions
{
    extension(SlashPath path)
    {
        /// <summary>Enumerates the relative directory and its parents up to the empty root path.</summary>
        public IEnumerable<SlashPath> Ancestors()
        {
            var directory = path.Value.TrimEnd('/');

            while (directory.Length > 0)
            {
                yield return directory;

                var index = directory.LastIndexOf('/');
                directory = index < 0 ? string.Empty : directory[..index];
            }

            // core: Always return the empty path too to search the root.
            yield return string.Empty;
        }

        public SlashPath Join(SlashPath other) => Path.Join(path, other);
    }
}
