using System;
using System.Linq;
using System.Threading.Tasks;
using Aion.Apps.Daemon;
using Aion.Core;
using Aion.Data;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Util;
using Xunit;

namespace Aion.Tests.Util;

public class ScheduleWorkflowTest(TestWebApplication testApp) : IClassFixture<TestWebApplication>, IAsyncLifetime
{
    private IScheduler Scheduler { get; set; } = null!;

    public async ValueTask InitializeAsync()
    {
        // meta: Gets a clean scheduler for each test.
        var factory = testApp.Services.GetRequiredService<ISchedulerFactory>();
        Scheduler = await factory.GetScheduler();
        await Scheduler.Clear();
    }

    [Fact]
    public async Task CanScheduleWorkflow()
    {
        using var scope = testApp.Services.CreateScope();
        var scheduleWorkflow = scope.ServiceProvider.GetRequiredService<ScheduleWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        await scheduleWorkflow.Default<WorkflowDefaultJob>(WorkflowPattern.Parse("**/hello-npc.json"));

        var logs = logEvents.WhereLogger<ScheduleWorkflow>();
        var last = logs.WhereProperty(ActivityStatus.Ended).Single();

        Assert.Equal("default://workflows.hello/hello-npc", last.Scalar<string>("workflow.trigger.key"));
        Assert.Equal("0/5 * * * * ?", last.Scalar<string>("workflow.trigger.cron"));
        Assert.Equal(ScheduleWorkflow.Branch.WhenScheduleJob.Value, last.Scalar<string>(ActivityBranch.Name));
    }

    [Fact]
    public async Task CanRescheduleWorkflow()
    {
        using var scope = testApp.Services.CreateScope();
        var scheduleWorkflow = scope.ServiceProvider.GetRequiredService<ScheduleWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        await scheduleWorkflow.Default<WorkflowDefaultJob>(WorkflowPattern.Parse("**/hello-npc.json"));

        var triggerKey = ScheduleWorkflow.TriggerKey(WorkflowMode.Default, "hello/hello-npc");

        var trigger = Assert.IsAssignableFrom<ICronTrigger>(await Scheduler.GetTrigger(triggerKey));
        Assert.Equal("0/5 * * * * ?", trigger.CronExpressionString);

        await scheduleWorkflow.Default<WorkflowDefaultJob>(WorkflowPattern.Parse("**/hello-npc.yaml"));
        trigger = Assert.IsAssignableFrom<ICronTrigger>(await Scheduler.GetTrigger(triggerKey));
        Assert.Equal("0/5 1 * * * ?", trigger.CronExpressionString);
    }

    [Fact]
    public async Task UsesWorkflowNameForCustomTriggerIdentity()
    {
        using var scope = testApp.Services.CreateScope();
        var scheduleWorkflow = scope.ServiceProvider.GetRequiredService<ScheduleWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        await scheduleWorkflow.Custom<WorkflowCustomJob>
        (
            WorkflowPattern.Parse("hello/hello-npc.json"),
            new WorkflowOverride { StartAt = DateTimeOffset.UtcNow.AddHours(1) }
        );

        var key = new TriggerKey("hello/hello-npc", "custom://workflows");
        Assert.NotNull(await Scheduler.GetTrigger(key));

        var scheduled = logEvents.WhereLogger<ScheduleWorkflow>().WhereProperty(ScheduleWorkflow.Branch.WhenScheduleJob).Single();
        Assert.Equal(key.ToString(), scheduled.Scalar<string>("workflow.trigger.key"));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
