using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.FileSystemGlobbing;

namespace Aion.Util.Dotnet;

public static class StringExtensions
{
    public static bool IsLike(this string text, string? pattern, StringComparison comparison = StringComparison.OrdinalIgnoreCase)
    {
        var matcher = new Matcher(comparison);
        matcher.AddInclude(pattern ?? "*");
        return matcher.Match(text).HasMatches;
    }

    public static string Join(this IEnumerable<string> values, string separator) => string.Join(separator, values);

    extension(string value)
    {
        public string ToSlash()
        {
            ArgumentException.ThrowIfNullOrEmpty(value);

            return value.Replace('\\', '/');
        }

        public int Depth()
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            return value.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries).Length;
        }
    }
}