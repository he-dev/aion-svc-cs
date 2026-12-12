using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Util;

public class StartProcess(ILogger<StartProcess> logger)
{
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Starts the specified process.
    /// </summary>
    /// <remarks>
    /// Logs such properties as: <c>process.id</c>, <c>process.file_name</c>, <c>process.arguments</c>, <c>process.exit_code</c>,
    /// <c>process.stdout</c>, <c>process.stderr</c>
    /// </remarks>
    /// <param name="startInfo">Which process to start with what arguments.</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public async Task<bool> Invoke(ProcessStartInfo startInfo, CancellationToken cancellationToken = default)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal]);
        logger.With.First.LogInformation("Starting process {process.file_name} with arguments {process.arguments}.", startInfo.FileName, startInfo.Arguments);

        // ReSharper disable once UsingStatementResourceInitialization
        using var process = new Process { StartInfo = startInfo };

        var stdOutCompletion = new TaskCompletionSource<bool>();
        var stdErrCompletion = new TaskCompletionSource<bool>();

        process.OutputDataReceived += (_, e) => { OnDataReceived(e, stdOutCompletion, ConsoleStreamType.StdOut); };
        process.ErrorDataReceived += (_, e) => { OnDataReceived(e, stdErrCompletion, ConsoleStreamType.StdErr); };

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            if (process.Start())
            {
                logger.LogDebug("Process {process.id} started.", process.Id);

                // core: Background processes are not allowed to expect any input. Not respecting the EOF means for them, they're gonna hit the timeout.
                process.StandardInput.Close();

                // meta: Reads the output stream first and then waits because deadlocks are possible.
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                await process.WaitForExitAsync(cancellationToken);
                await Task.WhenAll(stdOutCompletion.Task, stdErrCompletion.Task).WaitAsync(cancellationToken);

                logger.With.Last.LogInformation("Process {process.id} exited with code {process.exit_code}.", process.Id, process.ExitCode);

                return process.ExitCode == 0;
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Process {process.id:l} has been cancelled.", process.Id);

            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    // core: Let's give the process a chance to exit.
                    logger.LogDebug("Waiting {process.kill_timeout_s} s for process {process.id} to exit.", KillTimeout.TotalSeconds, process.Id);
                    using var killCtc = new CancellationTokenSource(KillTimeout);
                    await process.WaitForExitAsync(killCtc.Token);
                    logger.With.Last.LogDebug("Process {process.id} was killed.", process.Id);
                }
            }
            catch (OperationCanceledException)
            {
                logger.With.Last.LogWarning("Process {process.id} could not be be killed within {process.kill_timeout_s} s.", process.Id, KillTimeout.TotalSeconds);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                logger.With.Last.LogInformation("Process {process.id} had already exited.", process.Id);
            }
            catch (Exception ex)
            {
                logger.With.Last.LogError(ex, "Unable to kill process {process.id}.", process.Id);
            }

            throw;
        }

        return false;
    }

    // util: Let's not write this code twice...
    private void OnDataReceived(DataReceivedEventArgs e, TaskCompletionSource<bool> stdStreamCompletion, ConsoleStreamType consoleStreamType)
    {
        // meta: The output stream has been closed, i.e., the process has terminated.
        if (e.Data is null)
        {
            stdStreamCompletion.TrySetResult(true);
            logger.LogDebug("End of console stream.");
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

// core: Allows us to distinguish the source of various log entries.
public enum ConsoleStreamType
{
    StdOut,
    StdErr,
}