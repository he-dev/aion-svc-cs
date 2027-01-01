using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Threading.Tasks;
using Aion.Apps.Daemon;
using Aion.Core;
using Aion.Data.JobInputs;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Quartz.Diagnostics;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Util;
using Xunit;

namespace Aion.Tests.Apps.Daemon;

public class JobTracingTest(TestWebApplication testApp) : IClassFixture<TestWebApplication>
{
    [Fact]
    public async Task AssignsDistinctRootTracesToOverlappingFiringsOfTheSameJob()
    {
        using var ambient = new Activity("start-scheduler").Start();
        using var scope = testApp.Services.CreateScope();
        var scheduler = await scope.ServiceProvider.GetRequiredService<ISchedulerFactory>().GetScheduler();
        await scheduler.Clear();

        // Schedule directly because Aion normally disallows concurrent executions of the same job.
        var trigger = TriggerBuilder.Create<WorkflowCustomJob>()
            .UsingInput(new WorkflowCustomInput { WorkflowName = "tests/tracing", WorkflowSteps = ["first", "second"] })
            .WithSimpleSchedule(schedule => schedule.WithInterval(TimeSpan.FromMilliseconds(1)).WithRepeatCount(1))
            .Build();
        await scheduler.ScheduleJob<WorkflowCustomJob>(trigger);

        using var subscription = scope.ObservableSink.SubscribeBuffer(out var logs);
        var events = scope.ObservableSink
            .Where(e => e.LoggerIs<WorkflowCustomJob>())
            .Select(e => (Event: e, Job: Activity.Current, Quartz: Activity.Current?.Parent))
            .Take(4)
            .ToArray()
            .Timeout(TimeSpan.FromSeconds(20))
            .ToTask();

        try
        {
            await scheduler.Start();
            var firings = await events;
            Assert.Equal(["init", "init", "okay", "okay"], firings.Select(x => x.Event.Scalar<string>("activity.event")));

            var starts = firings.Take(2).ToArray();
            Assert.NotEqual(starts[0].Job!.TraceId, starts[1].Job!.TraceId);
            foreach (var start in starts)
            {
                var root = Assert.NotNull(start.Quartz);
                Assert.Equal(QuartzInstrumentation.ActivitySourceName, root.Source.Name);
                Assert.Equal(OperationName.Job.Execute, root.OperationName);
                Assert.Null(root.ParentId);
                Assert.NotEqual(default, root.TraceId);
                Assert.NotEqual(ambient.TraceId, root.TraceId);
                Assert.Equal(root.TraceId, start.Job!.TraceId);
                Assert.Equal(root.SpanId, start.Job.ParentSpanId);

                var traceId = root.TraceId.ToHexString();
                var completed = firings.Skip(2).Single(x => x.Event.Scalar<string>("trace.id") == traceId);
                Assert.Same(start.Job, completed.Job);
                var workflow = logs.WhereLogger<ExecuteWorkflow>().Single(e =>
                    e.Scalar<string>("trace.id") == traceId && e.Scalar<string>("activity.event") == "okay");
                Assert.Equal(start.Job.SpanId.ToHexString(), workflow.Scalar<string>("trace.parent_id"));

                var steps = logs.WhereLogger<ExecuteStep>().Where(e =>
                    e.Scalar<string>("trace.id") == traceId && e.ScalarExists("workflow.step.file_name")).ToArray();
                Assert.Equal(2, steps.Length);
                Assert.NotEqual(steps[0].SpanId, steps[1].SpanId);
                foreach (var step in steps)
                {
                    var message = $"{traceId}/{step.SpanId!.Value.ToHexString()}";
                    Assert.Equal(["--message", message], step.Sequence<string>("workflow.step.arguments"));
                    Assert.Contains(logs, e => e.ScalarExists("process.stdout") && e.Scalar<string>("process.stdout").Contains(message));
                }

                var path = Path.Combine(Path.GetTempPath(), "aion", "aion-1", "tracing", $"{traceId}.log");
                var lines = await File.ReadAllLinesAsync(path);
                Assert.All(lines, line => Assert.StartsWith($"{traceId} ", line));
                Assert.Equal($"{traceId} Aion.Core.ExecuteWorkflow {workflow.SpanId}", lines.Last());
            }
        }
        finally
        {
            await scheduler.Standby();
        }
    }
}
