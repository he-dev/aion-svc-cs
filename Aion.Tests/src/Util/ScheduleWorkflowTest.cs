using System;
using System.Linq;
using System.Threading.Tasks;
using Aion.Core.Hello.Jobs;
using Aion.Core.Magic.Workflows;
using Aion.Data;
using Aion.Util.Serilog;
using Aion.Util.Wiretap;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Wiretap.Data;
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
        var forkLogging = scope.ServiceProvider.GetRequiredService<ForkLogging>();
        var scheduleWorkflow = scope.ServiceProvider.GetRequiredService<ScheduleWorkflow>();

        var inMemoryFork = new InMemoryFork();
        using var unsubscribe = forkLogging.Into(inMemoryFork);

        await scheduleWorkflow.AsCron<WorkflowDefaultJob>("**/hello-npc.json");

        var logs = inMemoryFork.WhereLogger<ScheduleWorkflow>();
        var last = logs.Single(ActivityEvent.Last);

        Assert.Equal("default://workflows.hello/hello-npc", last.Scalar<string>("workflow.trigger.key"));
        Assert.Equal("0/5 * * * * ?", last.Scalar<string>("workflow.trigger.cron"));
        Assert.Equal(ScheduleWorkflow.Toast.ScheduleJobComplete.Value, last.Scalar<string>(ActivityToast.Key));
    }

    [Fact]
    public async Task CanRescheduleWorkflow()
    {
        using var scope = testApp.Services.CreateScope();
        var forkLogging = scope.ServiceProvider.GetRequiredService<ForkLogging>();
        var scheduleWorkflow = scope.ServiceProvider.GetRequiredService<ScheduleWorkflow>();

        var inMemoryFork = new InMemoryFork();
        using var unsubscribe = forkLogging.Into(inMemoryFork);

        await scheduleWorkflow.AsCron<WorkflowDefaultJob>("**/hello-npc.json");

        var triggerKey = ScheduleWorkflow.TriggerKey(WorkflowMode.Default, new WorkflowPath("", "hello/hello-npc"));

        var trigger = Assert.IsAssignableFrom<ICronTrigger>(await Scheduler.GetTrigger(triggerKey));
        Assert.Equal("0/5 * * * * ?", trigger.CronExpressionString);

        await scheduleWorkflow.AsCron<WorkflowDefaultJob>("**/hello-npc.yaml");
        trigger = Assert.IsAssignableFrom<ICronTrigger>(await Scheduler.GetTrigger(triggerKey));
        Assert.Equal("0/5 1 * * * ?", trigger.CronExpressionString);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}