using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Util;

public class KillProcess(ILogger<KillProcess> logger)
{
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Requests termination of the process tree and waits for the root process to exit.</summary>
    /// <remarks>Logs termination failures locally so the caller can propagate the original cancellation.</remarks>
    public async Task WaitForExit(Process process)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<KillProcess>(), [
            ActivityStory.Internal,
            ("process.id", process.Id),
            ("process.kill_timeout_s", KillTimeout.TotalSeconds),
        ]);
        logger.Wired.Init.LogInformation("Kill process {process.id} - {activity.event:l}", Wired.FromScope, Wired.FromScope);

        try
        {
            if (process.HasExited)
            {
                logger.Wired.Veto.LogInformation("Kill process {process.id} - {activity.event:l}: already exited", Wired.FromScope, Wired.FromScope);
                return;
            }

            process.Kill(entireProcessTree: true);

            logger.Wired.Tick.LogDebug("Waiting up to {process.kill_timeout_s} s for process {process.id} to exit", Wired.FromScope, Wired.FromScope);

            // note: Killing the process should work immediately but just in case, we give it a short grace-period.
            using var timeout = new CancellationTokenSource(KillTimeout);
            await process.WaitForExitAsync(timeout.Token);

            logger.Wired.Okay.LogInformation("Kill process {process.id} - {activity.event:l}: exited", Wired.FromScope, Wired.FromScope);
        }
        catch (OperationCanceledException)
        {
            logger.Wired.Halt.LogError(
                "Kill process {process.id} - {activity.event:l}: waiting for exit timed out after {process.kill_timeout_s} s",
                Wired.FromScope, Wired.FromScope, Wired.FromScope);
        }
        // note: The process can exit between HasExited and Kill.
        catch (InvalidOperationException) when (process.HasExited)
        {
            logger.Wired.Veto.LogInformation("Kill process {process.id} - {activity.event:l}: already exited", Wired.FromScope, Wired.FromScope);
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.LogError(ex, "Kill process {process.id} - {activity.event:l}: unable to terminate", Wired.FromScope, Wired.FromScope);
        }
    }
}