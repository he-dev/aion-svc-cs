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

namespace Aion.Core;

public class SaveFile
(
    ILogger<SaveFile> logger
)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task ToRepository<T>(RepositoryFilePath path, T value) where T : class
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);

        using var scope = logger.BeginScopeAbout(Code.CallerOf<SaveFile>());

        try
        {
            await ByDispatch(path, value);

            logger.Wired.Okay.LogInformation("Save file to {file.path} - {activity.event:l}", path.Relative.Value, Wired.FromScope);
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Save file to {file.path} - {activity.event:l}", path.Relative.Value, Wired.FromScope);
            throw;
        }
    }

    private async Task ByDispatch<T>(RepositoryFilePath path, T value) where T : class
    {
        switch (path.Extension.ToLowerInvariant())
        {
            case ".json" or ".lock":
                logger.Wired.Tick.LogDebug("The file format for {file.path} is {file.format}", path.Relative.Value, "JSON");

                // note: If the file already exists, opening it for writing would immediately truncate it.
                // Should serialization subsequently fail, we would lose its original contents.
                // meta: We therefore serialize the replacement into memory first.
                var json = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
                await File.WriteAllBytesAsync(path.Full, json);
                break;

            default:
                throw new NotSupportedException($"Unsupported file extension '{path.Extension}'.");
        }
    }
}
