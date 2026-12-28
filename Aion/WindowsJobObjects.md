# Windows Job Objects

**Status — proposed for the Windows service.** Aion currently relies on Quartz cancellation and `KillProcess` for cleanup. The operating-system safeguard described here has yet to be implemented.

## Why Aion needs a last resort

An operator may have permission to stop Aion through Windows Services but lack permission to terminate a process that Aion started under the service account. If Aion crashes or shutdown interrupts cleanup, a workflow could keep running after the service has gone away.

The goal is for Windows to terminate any remaining processes owned by Aion when the service process exits, even if none of Aion's shutdown handlers run.

Keep `KillProcess` for step timeouts and cancellation. A service-wide job cannot selectively terminate one workflow while the others continue.

## One job for the service process

A [Windows Job Object](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects) groups operating-system processes. It is unrelated to a Quartz job.

Before Quartz can launch a workflow, assign Aion itself to an unnamed job with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`. Child processes normally inherit job membership at creation. This avoids the race in which a newly launched process starts its own children before Aion can assign it to the job. It also lets us keep the existing `ProcessStartInfo` and stream redirection in `StartProcess`.

**Children should inherit membership, but must not inherit the job handle.** Windows terminates the remaining members when the **last handle** closes. A child holding a copy could keep the job alive after Aion exits.

This design assumes a dedicated service process. It covers processes that remain in the job. Work delegated to an independent service or launched outside the job needs separate consideration.

## Win32 registration

.NET 10 has no built-in managed Job Object abstraction. Use [Microsoft CsWin32](https://microsoft.github.io/CsWin32/docs/getting-started.html) to generate the native bindings at build time. Add `Microsoft.Windows.CsWin32` as a private build dependency and list the required symbols in `NativeMethods.txt`.

```text
CreateJobObject
SetInformationJobObject
AssignProcessToJobObject
JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
```

The generator supplies the native layouts of `JOBOBJECT_EXTENDED_LIMIT_INFORMATION`, `JOBOBJECT_BASIC_LIMIT_INFORMATION` and `IO_COUNTERS`, including pointer-sized fields and alignment.

1. Call [CreateJobObject](https://learn.microsoft.com/en-us/windows/win32/api/jobapi2/nf-jobapi2-createjobobjectw) with null security attributes and a null name. The returned handle is non-inheritable.
2. Set `BasicLimitInformation.LimitFlags` to `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`. Pass the extended limits to [SetInformationJobObject](https://learn.microsoft.com/en-us/windows/win32/api/jobapi2/nf-jobapi2-setinformationjobobject) using `JobObjectExtendedLimitInformation`.
3. Call [AssignProcessToJobObject](https://learn.microsoft.com/en-us/windows/win32/api/jobapi2/nf-jobapi2-assignprocesstojobobject) with the job handle and the current process handle.

Check each native result and capture the Win32 error immediately on failure. Release the handle if setup fails before assignment. Decide whether the service should refuse to start if containment cannot be established.

## Handle lifetime

**Closing the last handle while Aion is still running can terminate Aion itself.** A local `using` declaration, finalization of an unreachable safe handle or disposal by the DI container could cut shutdown short.

Keep the sole handle rooted for the entire process lifetime. Let Windows close it during process teardown, after Aion has had the opportunity to finish normal cleanup. Document this ownership decision alongside the implementation.

## Proposed integration

Place `ContainChildProcesses` in `Util/Windows/ContainChildProcesses.cs`. The following sketch belongs before `app.Run()` in `Program.cs`. The service-host check is essential because integration tests run Aion inside the test runner.

```csharp
if (OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService())
{
    app.Services.GetRequiredService<ContainChildProcesses>().UntilProcessExit();
}

app.Run();
```

Confirm the service-host detection against the eventual deployment method. Verify assignment under the intended LocalService identity, particularly if the service host already belongs to a job. Windows imposes [restrictions on nested jobs](https://learn.microsoft.com/en-us/windows/win32/procthread/nested-jobs).

## How to verify automatic cleanup

The existing `ShutdownTest` exercises orderly cancellation. To verify the operating-system safeguard independently, run the owner in a separate process.

1. Have the owner register itself and launch a long-running NPC.
2. Report NPC's PID once it is ready. Have the test obtain a handle and confirm NPC is alive.
3. Forcibly terminate **only the owner**. Calling `Kill(entireProcessTree: true)` here would let the test perform the cleanup it is meant to verify.
4. Wait for NPC to exit within a bounded deadline and verify its exit through the OS. Clean up any survivor after recording the result.

Finally, stop the installed service through Windows Services under the intended account and verify that no contained processes survive.
