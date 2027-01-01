using System;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Threading.Tasks;
using Aion.Apps.Daemon;
using Aion.Core;
using Aion.Data.JobInputs;
using Aion.Util;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Quartz;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;
using Xunit;

namespace Aion.Tests.Apps.Daemon;

public class ShutdownTest(ShutdownExecution execution) : IClassFixture<ShutdownExecution>
{
    [Fact]
    public void CancelsRunningJob()
    {
        var ended = execution.Logs.WhereLogger<WorkflowDefaultJob>().WhereProperty(ActivityStatus.Ended).Single();

        Assert.Equal("halt", ended.Scalar<string>("activity.event"));
    }

    [Fact]
    public void CancelsRunningWorkflow()
    {
        var ended = execution.Logs.WhereLogger<ExecuteWorkflow>().WhereProperty(ActivityStatus.Ended).Single();

        Assert.Equal("halt", ended.Scalar<string>("activity.event"));
    }

    [Fact]
    public void CancelsRunningStep()
    {
        var logs = execution.Logs.Where(e => e.ScalarEquals(("workflow.step.name", "waits-for-shutdown")));
        var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();

        Assert.Equal("halt", ended.Scalar<string>("activity.event"));
        Assert.True(ended.ScalarEquals(ExecuteStep.Toast.WhenCancelled));
    }

    [Fact]
    public void TerminatesRunningProcess()
    {
        var ended = execution.Logs.WhereLogger<KillProcess>().WhereProperty(ActivityStatus.Ended).Single();

        Assert.Equal("okay", ended.Scalar<string>("activity.event"));
        Assert.True(execution.ProcessExitedAtShutdown);
    }

    [Fact]
    public void DoesNotExecuteRemainingSteps()
    {
        Assert.DoesNotContain(execution.Logs, e => e.ScalarEquals(("workflow.step.name", "must-not-execute")));
    }
}

/// <summary>Records a host shutdown while a default job is running an external process.</summary>
public sealed class ShutdownExecution : IAsyncLifetime
{
    private TestWebApplication TestApp { get; } = new();

    public LogEventBuffer Logs { get; } = new();

    public bool ProcessExitedAtShutdown { get; private set; }

    public async ValueTask InitializeAsync()
    {
        using var scope = TestApp.Services.CreateScope();
        var host = scope.ServiceProvider.GetRequiredService<IHost>();
        var scheduler = await scope.ServiceProvider.GetRequiredService<ISchedulerFactory>().GetScheduler();
        // TestWebApplication leaves Quartz stopped. Clear the application's schedules so
        // only our default job can produce process events when we start the scheduler.
        await scheduler.Clear();

        var trigger =
            TriggerBuilder
                .Create<WorkflowDefaultJob>()
                .UsingInput(new WorkflowDefaultInput { WorkflowName = "integration/shutdown" })
                .StartNow()
                .Build();

        await scheduler.ScheduleJob<WorkflowDefaultJob>(trigger);

        // StartNow makes the trigger due immediately. Subscribe before starting Quartz
        // so neither the recording nor the readiness check misses the first events.
        using var subscription = scope.ObservableSink.Subscribe(Logs);
        var processEvents = scope.ObservableSink.Where(e => e.LoggerIs<StartProcess>());

        // Zip waits for both the process ID and NPC's announcement that it is about
        // to sleep. Only then can we initiate shutdown and verify which process exits.
        // ToTask subscribes immediately, even though we await the result later.
        // The two 20-second deadlines keep the test well inside NPC's 60-second sleep.
        var ready =
            processEvents
                .Where(e => e.ScalarExists("process.id"))
                .Zip(processEvents.Where(e => e.ScalarEquals(("process.stdout", "Waiting 60 seconds..."))), (started, _) => started.Scalar<int>("process.id"))
                .FirstAsync()
                .Timeout(TimeSpan.FromSeconds(20))
                .ToTask();

        // Both subscriptions are active, so we can now let Quartz fire the pending
        // trigger. Start waits for the scheduler to start. The job runs independently.
        await scheduler.Start();

        // Wait until NPC is actually running before requesting shutdown.
        using var process = Process.GetProcessById(await ready);
        Assert.False(process.HasExited);

        // Stopping the host lets Quartz's hosted service initiate shutdown as it does in production.
        // ShutdownJobInterruption.Always signals the running job's cancellation token.
        // WaitForJobsToComplete lets the job terminate NPC and unwind before shutdown returns.
        // https://www.quartz-scheduler.net/docs/4.x/operations/shutdown/
        await host.StopAsync().WaitAsync(TimeSpan.FromSeconds(20));

        // Check the OS immediately so later fixture cleanup cannot mask a surviving process.
        ProcessExitedAtShutdown = process.HasExited;
    }

    public ValueTask DisposeAsync() => TestApp.DisposeAsync();
}
