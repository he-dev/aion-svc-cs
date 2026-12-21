using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Util.Dotnet;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class LoadFile
(
    ILogger<LoadFile> logger
)
{
    private static readonly IImmutableList<string> Extensions = [".json", ".yaml", ".yml"];

    public async Task<T?> SingleOrNull<T>(string path) where T : class
    {
        var matches = await Task.WhenAll
        (
            FromJsonOrNull<T>(path),
            FromYamlOrNull<T>(path)
        );

        // core: There can be only one file as the path is absolute.
        return matches.SingleOrDefault(x => x is not null);
    }

    private async Task<T?> FromJsonOrNull<T>(string path) where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            // core: This extension is supported.
            case ".json":
                if (!Path.Exists(path))
                {
                    logger.Wired.Tick.LogError("Load JSON from {path} - {activity.event:l}: does not exist.", path, Wired.FromScope);
                    return null;
                }

                break;
            default:
                logger.Wired.Tick.LogDebug("Load JSON from {path} - {activity.event:l}: unsupported extension.", path, Wired.FromScope);
                return null;
        }


        try
        {
            await using var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return await JsonSerializer.DeserializeAsync<T>(fileStream, new JsonSerializerOptions
            {
                ReadCommentHandling = JsonCommentHandling.Skip,
                PropertyNameCaseInsensitive = true,
                AllowTrailingCommas = true,
                Converters =
                {
                    new JsonStringEnumConverter()
                }
            });
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load JSON from {path} - {activity.event:l}: cannot digest it.", path, Wired.FromScope);
            return null;
        }
    }

    private async Task<T?> FromYamlOrNull<T>(string path) where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            // core: This extension is supported.
            case ".yaml" or ".yml":
                if (!Path.Exists(path))
                {
                    logger.Wired.Tick.LogError("Load YAML from {path} - {activity.event:l}: does not exist.", path, Wired.FromScope);
                    return null;
                }

                break;
            default:
                logger.Wired.Tick.LogDebug("Load YAML from {path} - {activity.event:l}: unsupported extension.", path, Wired.FromScope);
                return null;
        }

        try
        {
            var contents = await File.ReadAllTextAsync(path);
            var deserializer =
                new YamlDotNet
                        .Serialization
                        .DeserializerBuilder()
                    .WithCaseInsensitivePropertyMatching()
                    .Build();
            return deserializer.Deserialize<T>(contents);
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load YAML {path} - {activity.event:l}: cannot digest it.", path, Wired.FromScope);
            return null;
        }
    }
}