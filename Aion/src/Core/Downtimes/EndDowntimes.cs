using System;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Aion.Data;
using Microsoft.Extensions.Logging;
using Serilog.Events;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Util;
using Wiretap.Util;

namespace Aion.Core.Downtimes;

public class EndDowntimes
(
    ILogger<EndDowntimes> logger,
    ObservableSink observableSink,
    LockRepository lockRepository,
    SearchRepository searchRepository,
    DeleteFile deleteFile
)
{
    public async Task Where(FilePattern filePattern)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<EndDowntimes>(),
        [
            ActivityStory.Baseline,
            ("workflow.pattern", filePattern.Value)
        ]);

        using var repositoryLock = await lockRepository.Exclusively();
        var downtimes = searchRepository.ForDowntimes(filePattern);

        if (downtimes.Count == 0)
        {
            logger.Wired.Halt.LogWarning("End downtimes for {workflow.pattern} - {activity.event:l}: no matching downtimes", Wired.FromScope, Wired.FromScope);
            return;
        }

        var subscription =
            observableSink
                .ForCurrentTrace()
                .Where(e => e.LoggerIs<EndDowntimes>() && e.Level >= LogEventLevel.Error)
                .SubscribeBuffer(out var errors);

        using (subscription)
        {
            foreach (var downtimePath in downtimes)
            {
                try
                {
                    deleteFile.FromRepository(downtimePath);

                    logger.Wired.Tick.LogInformation("Downtime for {workflow.name} has ended", downtimePath.Name);
                }
                catch (Exception e)
                {
                    logger.Wired.Tick.LogError(e, "Unable to end downtime for {workflow.name}", downtimePath.Name);
                }
            }
        }

        if (errors.Count == 0)
        {
            logger.Wired.Okay.LogInformation(
                "End downtimes for {workflow.pattern} - {activity.event:l}: {workflow.count} workflow(s)",
                Wired.FromScope, Wired.FromScope, downtimes.Count);
        }
        else
        {
            logger.Wired.Fail.LogError(
                "End downtimes for {workflow.pattern} - {activity.event:l}: {workflow.failed} of {workflow.count} workflows failed",
                Wired.FromScope, Wired.FromScope, errors.Count, downtimes.Count);
        }
    }
}
