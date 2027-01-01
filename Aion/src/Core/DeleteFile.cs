using System;
using System.IO;
using Aion.Data;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class DeleteFile(ILogger<DeleteFile> logger)
{
    public void FromRepository(RepositoryFilePath path)
    {
        ArgumentNullException.ThrowIfNull(path);

        using var scope = logger.BeginScopeAbout(Code.CallerOf<DeleteFile>());

        try
        {
            File.Delete(path.Full);
            logger.Wired.Okay.LogInformation("Delete file {file.path} - {activity.event:l}", path.Relative.Value, Wired.FromScope);
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Delete file {file.path} - {activity.event:l}", path.Relative.Value, Wired.FromScope);
            throw;
        }
    }
}
