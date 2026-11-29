using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Wiretap.Core;

namespace Aion.Util;

public class StartProcess(ILogger<StartProcess> logger)
{
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(3);

    public async Task<bool> Invoke
    (
        string fileName,
        string arguments,
        string workingDirectory,
        IDictionary<string, string> environment,
        CancellationToken cancellationToken = default
    )
    {
        // note: If you run a bash-script on Linux, it is possible that ExitCode can be 255.
        // To fix it, you can try to add the "#!/bin/bash" header to the script.
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (var (name, value) in environment)
        {
            process.StartInfo.Environment[name] = value;
        }

        var stdOutCompletion = new TaskCompletionSource<bool>();
        var stdErrCompletion = new TaskCompletionSource<bool>();

        process.OutputDataReceived += (_, e) => { OnDataReceived(e, stdOutCompletion, ConsoleStreamType.StdOut); };
        process.ErrorDataReceived += (_, e) => { OnDataReceived(e, stdErrCompletion, ConsoleStreamType.StdErr); };

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            if (process.Start())
            {
                logger.Internal.With(("process.id", process.Id)).LogInformation
                (
                    "Process {process.file_name} runs with arguments {process.arguments}.",
                    process.StartInfo.FileName,
                    process.StartInfo.Arguments
                );

                // core: Background processes are not allowed to expect any input. Not respecting the EOF means for them, they're gonna hit the timeout.
                process.StandardInput.Close();

                // meta: Reads the output stream first and then waits because deadlocks are possible.
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                await process.WaitForExitAsync(cancellationToken);
                await Task.WhenAll(stdOutCompletion.Task, stdErrCompletion.Task).WaitAsync(cancellationToken);

                logger.Internal.LogInformation("Process {process.id} exit-code: {process.exit_code:l}.", process.StartInfo.FileName, process.ExitCode);

                return process.ExitCode == 0;
            }
        }
        catch (OperationCanceledException)
        {
            logger.Internal.LogWarning("Process {process.id:l} cancelled.", process.Id);

            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    // core: Let's give the process a chance to exit.
                    logger.Internal.LogDebug("Waiting {process.kill_timeout_s:N0} s for process {process.id:l} to exit.", KillTimeout.TotalSeconds, process.Id);
                    using var killCtc = new CancellationTokenSource(KillTimeout);
                    await process.WaitForExitAsync(killCtc.Token);
                    logger.Internal.LogDebug("Process {process.id} was killed.", process.Id);
                }
            }
            catch (OperationCanceledException)
            {
                logger.Internal.LogWarning("Process {process.id} could not be be killed within {process.kill_timeout_s} s.", process.Id, KillTimeout.TotalSeconds);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                logger.Internal.LogDebug("Process {process.id} had already exited.", process.Id);
            }
            catch (Exception ex)
            {
                logger.Internal.LogError(ex, "Unable to kill process {process.id}.", process.Id);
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
            logger.Internal.LogDebug("End of console stream.");
        }
        else
        {
            switch (consoleStreamType)
            {
                case ConsoleStreamType.StdOut: logger.Baseline.LogInformation("{StdOut}: {process.stdout}", consoleStreamType, e.Data); break;
                case ConsoleStreamType.StdErr: logger.Baseline.LogError("{StdErr}: {process.stderr}", consoleStreamType, e.Data); break;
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