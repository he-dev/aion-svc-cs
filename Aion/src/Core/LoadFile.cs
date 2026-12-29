using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Aion.Data;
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

    public async Task<T?> FromRepositoryOrDefault<T>(RepositoryFilePath path) where T : class
    {
        ArgumentNullException.ThrowIfNull(path);

        using var scope = logger.BeginScopeAbout(Code.CallerOf<LoadFile>());
        try
        {
            var matches = await Task.WhenAll
            (
                FromJsonOrNull<T>(path),
                FromYamlOrNull<T>(path)
            );

            // Each loader decides whether it supports the file. At most one may produce a result.
            return
                matches
                    .SingleOrDefault(x => x is not null)
                    .Also(result =>
                    {
                        logger
                            .Wired
                            .LogInformation("Load file from {file.path} - {activity.event:l}", path.Relative.Value, result is null ? ActivityEvent.Fail : ActivityEvent.Okay);
                    });
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load file from {file.path} - {activity.event:l}", path.Relative.Value, Wired.FromScope);
            return null;
        }
    }

    private async Task<T?> FromJsonOrNull<T>(RepositoryFilePath path) where T : class
    {
        using var about = logger.BeginScopeAbout(Code.CallerOf<LoadFile>());

        switch (path.Extension.ToLowerInvariant())
        {
            // core: This extension is supported.
            case ".json":
                if (!File.Exists(path.Full))
                {
                    logger.Wired.Halt.LogError("Load JSON from {file.path} - {activity.event:l}: does not exist", path.Relative.Value, Wired.FromScope);
                    return null;
                }

                break;
            default:
                logger.Wired.Veto.LogDebug("Load JSON from {file.path} - {activity.event:l}: unsupported extension", path.Relative.Value, Wired.FromScope);
                return null;
        }

        try
        {
            await using var fileStream = new FileStream(path.Full, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (await JsonSerializer.DeserializeAsync<T>(fileStream, JsonOptions) is { } result)
            {
                logger.Wired.Okay.LogInformation("Load JSON from {file.path} - {activity.event:l}", path.Relative.Value, Wired.FromScope);
                return result;
            }

            logger.Wired.Fail.LogError("Load JSON from {file.path} - {activity.event:l}: is empty or null", path.Relative.Value, Wired.FromScope);
            return null;
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load JSON from {file.path} - {activity.event:l}: cannot digest it", path.Relative.Value, Wired.FromScope);
            return null;
        }
    }

    private async Task<T?> FromYamlOrNull<T>(RepositoryFilePath path) where T : class
    {
        using var about = logger.BeginScopeAbout(Code.CallerOf<LoadFile>());

        switch (path.Extension.ToLowerInvariant())
        {
            // core: This extension is supported.
            case ".yaml" or ".yml":
                if (!File.Exists(path.Full))
                {
                    logger.Wired.Halt.LogError("Load YAML from {file.path} - {activity.event:l}: does not exist", path.Relative.Value, Wired.FromScope);
                    return null;
                }

                break;
            default:
                logger.Wired.Veto.LogDebug("Load YAML from {file.path} - {activity.event:l}: unsupported extension", path.Relative.Value, Wired.FromScope);
                return null;
        }

        try
        {
            var contents = await File.ReadAllTextAsync(path.Full);

            // Both formats use the same JSON binding rules. Infer unquoted scalars so booleans and numbers retain their types.
            // https://github.com/YamlDotNet/YamlDotNet/wiki/Samples.ConvertYamlToJson
            var deserializer =
                new DeserializerBuilder()
                    .WithDuplicateKeyChecking()
                    .WithAttemptingUnquotedStringTypeDeserialization()
                    .Build();
            var serializer =
                new SerializerBuilder()
                    .JsonCompatible()
                    .Build();

            var document = deserializer.Deserialize<object>(contents);
            var json = serializer.Serialize(document);

            if (JsonSerializer.Deserialize<T>(json, JsonOptions) is { } result)
            {
                logger.Wired.Okay.LogInformation("Load YAML from {file.path} - {activity.event:l}", path.Relative.Value, Wired.FromScope);
                return result;
            }

            logger.Wired.Fail.LogError("Load YAML from {file.path} - {activity.event:l}: is empty or null", path.Relative.Value, Wired.FromScope);
            return null;
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load YAML {file.path} - {activity.event:l}: cannot digest it", path.Relative.Value, Wired.FromScope);
            return null;
        }
    }
}