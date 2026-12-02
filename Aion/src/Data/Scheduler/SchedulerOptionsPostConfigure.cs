using System.IO;
using Aion.Util.Dotnet;
using Aion.Util.Scriban;
using Microsoft.Extensions.Options;

namespace Aion.Data.Scheduler;

public class SchedulerOptionsPostConfigure : IPostConfigureOptions<SchedulerOptions>
{
    public void PostConfigure(string? optionsName, SchedulerOptions scheduler)
    {
        var repositoryPath = RenderTemplate.String(scheduler.Repository.Path);

        // core: Renders the home path.
        scheduler.Repository = scheduler.Repository with
        {
            Path = Path.GetFullPath(repositoryPath).ToSlash()
        };
    }
}