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

    public Task<T> FromRepository<T>(RepositoryFilePath path) where T : class
    {
        ArgumentNullException.ThrowIfNull(path);

        return ByDispatch<T>(path);
    }

    public async Task<T?> FromRepositoryOrDefault<T>(RepositoryFilePath path) where T : class
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            return await ByDispatch<T>(path);
        }
        catch (Exception)
        {
            // note: ByDispatch has already logged the failure.
            return null;
        }
    }

    private async Task<T> ByDispatch<T>(RepositoryFilePath path) where T : class
    {
        using var about = logger.BeginScopeAbout(Code.CallerOf<LoadFile>());

        var format = "unknown";
        try
        {
            T result;
            switch (path.Extension.ToLowerInvariant())
            {
                case ".json" or ".lock":
                    format = "JSON";
                    result = await FromJson();
                    break;

                case ".yaml" or ".yml":
                    format = "YAML";
                    result = await FromYaml();
                    break;

                default:
                    throw new NotSupportedException($"Unsupported file extension '{path.Extension}'.");
            }

            logger.Wired.Okay.LogInformation("Load {file.format} from {file.path} - {activity.event:l}", format, path.Relative.Value, Wired.FromScope);

            return result;
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Load {file.format} from {file.path} - {activity.event:l}", format, path.Relative.Value, Wired.FromScope);
            throw;
        }

        async Task<T> FromJson()
        {
            await using var stream = new FileStream(path.Full, FileMode.Open, FileAccess.Read, FileShare.Read);

            return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions) ?? throw new InvalidDataException($"The file '{path.Relative}' contains null.");
        }

        async Task<T> FromYaml()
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

            return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? throw new InvalidDataException($"The file '{path.Relative}' contains null.");
        }
    }
}
