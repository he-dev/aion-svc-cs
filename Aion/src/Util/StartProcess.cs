using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Util;

public class StartProcess(ILogger<StartProcess> logger, KillProcess killProcess)
{
    /// <summary>
    /// Starts the specified process.
    /// </summary>
    /// <remarks>
    /// Logs such properties as: <c>process.id</c>, <c>process.file_name</c>, <c>process.arguments</c>, <c>process.exit_code</c>,
    /// <c>process.stdout</c>, <c>process.stderr</c>
    /// </remarks>
    /// <exception cref="NonZeroExitCodeException">The process exited with a nonzero code.</exception>
    public async Task WaitForExit(ProcessStartInfo startInfo, CancellationToken cancellationToken = default)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<StartProcess>(), [
            ActivityStory.Internal,
            ("process.file_name", startInfo.FileName),
            ("process.arguments", startInfo.Arguments),
        ]);
        logger.Wired.Init.LogInformation
        (
            "Execute process {process.file_name} with arguments {process.arguments} - {activity.event:l}",
            Wired.FromScope, Wired.FromScope, Wired.FromScope
        );

        // ReSharper disable once UsingStatementResourceInitialization
        using var process = new Process { StartInfo = startInfo };

        var stdOutCompletion = new TaskCompletionSource<bool>();
        var stdErrCompletion = new TaskCompletionSource<bool>();

        process.OutputDataReceived += (_, e) => { OnDataReceived(e, stdOutCompletion, ConsoleStreamType.StdOut); };
        process.ErrorDataReceived += (_, e) => { OnDataReceived(e, stdErrCompletion, ConsoleStreamType.StdErr); };

        // Before launch there is no process to terminate and no PID to log.
        if (cancellationToken.IsCancellationRequested)
        {
            logger.Wired.Halt.LogInformation("Execute process {process.file_name} - {activity.event:l}: cancelled before launch", Wired.FromScope, Wired.FromScope);
            cancellationToken.ThrowIfCancellationRequested();
        }

        int exitCode;
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException($"Could not start '{startInfo.FileName}'.");
            }

            logger.Wired.Tick.LogInformation
            (
                "Execute process {process.file_name} with arguments {process.arguments} - {activity.event:l}: PID={process.id}",
                Wired.FromScope, Wired.FromScope, Wired.FromScope, process.Id
            );

            // core: Background processes are not allowed to expect any input. Not respecting the EOF means for them, they're gonna hit the timeout.
            process.StandardInput.Close();

            // meta: Reads the output stream first and then waits because deadlocks are possible.
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(cancellationToken);
            await Task.WhenAll(stdOutCompletion.Task, stdErrCompletion.Task).WaitAsync(cancellationToken);
            exitCode = process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            await killProcess.WaitForExit(process);
            logger.Wired.Halt.LogInformation("Execute process {process.id} - {activity.event:l}: cancelled", process.Id, Wired.FromScope);

            throw;
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.LogError
            (
                "Execute process {process.file_name} with arguments {process.arguments} - {activity.event:l}: {process.error}",
                Wired.FromScope, Wired.FromScope, Wired.FromScope, ex.Message
            );

            throw;
        }

        if (exitCode != 0)
        {
            logger.Wired.Fail.LogError
            (
                "Execute process {process.file_name} with arguments {process.arguments} - {activity.event:l}: ExitCode={process.exit_code}",
                Wired.FromScope, Wired.FromScope, Wired.FromScope, exitCode
            );

            throw new NonZeroExitCodeException(exitCode);
        }

        logger.Wired.Okay.LogInformation
        (
            "Execute process {process.file_name} with arguments {process.arguments} - {activity.event:l}",
            Wired.FromScope, Wired.FromScope, Wired.FromScope
        );
    }

    // util: Let's not write this code twice...
    private void OnDataReceived(DataReceivedEventArgs e, TaskCompletionSource<bool> stdStreamCompletion, ConsoleStreamType consoleStreamType)
    {
        // meta: The output stream has been closed, i.e., the process has terminated.
        if (e.Data is null)
        {
            stdStreamCompletion.TrySetResult(true);
            logger.LogDebug("End of console stream");
        }
        else
        {
            switch (consoleStreamType)
            {
                case ConsoleStreamType.StdOut: logger.LogInformation("{StdOut:l}: {process.stdout:l}", consoleStreamType, e.Data); break;
                case ConsoleStreamType.StdErr: logger.LogError("{StdErr:l}: {process.stderr:l}", consoleStreamType, e.Data); break;
            }
        }
    }
}

public sealed class NonZeroExitCodeException(int exitCode) : Exception($"The process exited with code {exitCode}.")
{
    public int ExitCode { get; } = exitCode;
}

// core: Allows us to distinguish the source of various log entries.
public enum ConsoleStreamType
{
    StdOut,
    StdErr,
}
