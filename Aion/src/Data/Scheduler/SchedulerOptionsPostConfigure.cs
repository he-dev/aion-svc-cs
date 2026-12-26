using System.IO;
using Aion.Core;
using Aion.Util.Dotnet;
using Microsoft.Extensions.Options;

namespace Aion.Data.Scheduler;

public class SchedulerOptionsPostConfigure(RenderTemplate renderTemplate) : IPostConfigureOptions<SchedulerOptions>
{
    public void PostConfigure(string? optionsName, SchedulerOptions scheduler)
    {
        var repositoryPath = renderTemplate.String(scheduler.Repository.Path);

        // core: Renders the home path.
        scheduler.Repository = scheduler.Repository with
        {
            Path = Path.GetFullPath(repositoryPath).ToSlash()
        };
    }
}
