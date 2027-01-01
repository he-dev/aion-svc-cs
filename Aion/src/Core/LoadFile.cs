using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Aion.Data;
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

    public async Task<T> FromRepository<T>(RepositoryFilePath path) where T : class
    {
        ArgumentNullException.ThrowIfNull(path);

        using var scope = logger.BeginScopeAbout(Code.CallerOf<LoadFile>());

        try
        {
            var result = await ByDispatch<T>(path);

            logger.Wired.Okay.LogInformation("Load file from {file.path} - {activity.event:l}", path.Relative.Value, Wired.FromScope);
            return result;
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load file from {file.path} - {activity.event:l}", path.Relative.Value, Wired.FromScope);
            throw;
        }
    }

    public async Task<T?> FromRepositoryOrDefault<T>(RepositoryFilePath path) where T : class
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            return await FromRepository<T>(path);
        }
        catch (Exception)
        {
            // note: FromRepository has already logged the failure.
            return null;
        }
    }

    private Task<T> ByDispatch<T>(RepositoryFilePath path) where T : class
    {
        switch (path.Extension.ToLowerInvariant())
        {
            case ".json" or ".down":
                logger.Wired.Tick.LogDebug("The file format for {file.path} is {file.format}", path.Relative.Value, "JSON");
                return FromJson<T>(path);

            case ".yaml" or ".yml":
                logger.Wired.Tick.LogDebug("The file format for {file.path} is {file.format}", path.Relative.Value, "YAML");
                return FromYaml<T>(path);

            default:
                throw new NotSupportedException($"Unsupported file extension '{path.Extension}'.");
        }
    }

    private static async Task<T> FromJson<T>(RepositoryFilePath path) where T : class
    {
        await using var stream = new FileStream(path.Full, FileMode.Open, FileAccess.Read, FileShare.Read);

        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions) ?? throw new InvalidDataException($"The file '{path.Relative}' contains null.");
    }

    private static async Task<T> FromYaml<T>(RepositoryFilePath path) where T : class
    {
        var contents = await File.ReadAllTextAsync(path.Full);

        // note: Both formats use the same JSON binding rules. Infer unquoted scalars so booleans and numbers retain their types.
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

        return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? throw new InvalidDataException($"The file '{path.Relative}' contains null.");
    }
}
