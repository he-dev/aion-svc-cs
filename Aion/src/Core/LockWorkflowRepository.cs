using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public sealed class LockWorkflowRepository(ILogger<LockWorkflowRepository> logger)
{
    private static readonly SemaphoreSlim Semaphore = new(1, 1);

    /// <summary>Grants exclusive access until the caller disposes the returned scope.</summary>
    public async ValueTask<IDisposable> Exclusively()
    {
        using var about = logger.BeginScopeAbout(Code.CallerOf<LockWorkflowRepository>());
        logger.Wired.Init.LogDebug("Waiting for exclusive workflow repository access - {activity.event:l}", Wired.FromScope);

        var requested = Stopwatch.GetTimestamp();
        await Semaphore.WaitAsync();
        try
        {
            var acquired = Stopwatch.GetTimestamp();
            logger.Wired.Okay.LogDebug("Acquired exclusive workflow repository access - {activity.event:l}: waited {lock.wait}", Wired.FromScope, Stopwatch.GetElapsedTime(requested, acquired));
            return new Scope(logger, acquired);
        }
        catch
        {
            Semaphore.Release();
            throw;
        }
    }

    private sealed class Scope(ILogger<LockWorkflowRepository> logger, long acquired) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            var held = Stopwatch.GetElapsedTime(acquired);
            Semaphore.Release();
            using var about = logger.BeginScopeAbout(Code.CallerOf<Scope>());
            logger.Wired.Okay.LogDebug("Released exclusive workflow repository access - {activity.event:l}: held {lock.duration}", Wired.FromScope, held);
        }
    }
}
