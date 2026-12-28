using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Aion.Util.Dotnet;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;
using YamlDotNet.Serialization;

namespace Aion.Core;

public class LoadFile
(
    ILogger<LoadFile> logger
)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<T?> FromOrDefault<T>(string path) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using var scope = logger.BeginScopeAbout(Code.CallerOf<LoadFile>());
        try
        {
            if (!Path.IsPathFullyQualified(path))
            {
                logger.Wired.Veto.LogError("Load file from {file.path} - {activity.event:l}: path not fully qualified", path, Wired.FromScope);
                return null;
            }

            var matches = await Task.WhenAll
            (
                FromJsonOrNull<T>(path),
                FromYamlOrNull<T>(path)
            );

            // core: There can be only one file as the path is absolute.
            return
                matches
                    .SingleOrDefault(x => x is not null)
                    .Also(result =>
                    {
                        logger
                            .Wired
                            .LogInformation("Load file from {file.path} - {activity.event:l}", path, result is null ? ActivityEvent.Fail : ActivityEvent.Okay);
                    });
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load file from {file.path} - {activity.event:l}", path, Wired.FromScope);
            return null;
        }
    }

    private async Task<T?> FromJsonOrNull<T>(string path) where T : class
    {
        using var about = logger.BeginScopeAbout(Code.CallerOf<LoadFile>());

        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            // core: This extension is supported.
            case ".json":
                if (!Path.Exists(path))
                {
                    logger.Wired.Halt.LogError("Load JSON from {path} - {activity.event:l}: does not exist", path, Wired.FromScope);
                    return null;
                }

                break;
            default:
                logger.Wired.Veto.LogDebug("Load JSON from {path} - {activity.event:l}: unsupported extension", path, Wired.FromScope);
                return null;
        }

        try
        {
            await using var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return await JsonSerializer.DeserializeAsync<T>(fileStream, JsonOptions);
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load JSON from {path} - {activity.event:l}: cannot digest it", path, Wired.FromScope);
            return null;
        }
    }

    private async Task<T?> FromYamlOrNull<T>(string path) where T : class
    {
        using var about = logger.BeginScopeAbout(Code.CallerOf<LoadFile>());

        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            // core: This extension is supported.
            case ".yaml" or ".yml":
                if (!Path.Exists(path))
                {
                    logger.Wired.Halt.LogError("Load YAML from {path} - {activity.event:l}: does not exist", path, Wired.FromScope);
                    return null;
                }

                break;
            default:
                logger.Wired.Veto.LogDebug("Load YAML from {path} - {activity.event:l}: unsupported extension", path, Wired.FromScope);
                return null;
        }

        try
        {
            var contents = await File.ReadAllTextAsync(path);

            // Both formats use the same JSON binding rules. Infer unquoted scalars so booleans and numbers retain their types.
            // https://github.com/YamlDotNet/YamlDotNet/wiki/Samples.ConvertYamlToJson
            var deserializer = new DeserializerBuilder()
                .WithDuplicateKeyChecking()
                .WithAttemptingUnquotedStringTypeDeserialization()
                .Build();
            var serializer = new SerializerBuilder()
                .JsonCompatible()
                .Build();

            var document = deserializer.Deserialize<object>(contents);
            var json = serializer.Serialize(document);
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load YAML {path} - {activity.event:l}: cannot digest it", path, Wired.FromScope);
            return null;
        }
    }
}
