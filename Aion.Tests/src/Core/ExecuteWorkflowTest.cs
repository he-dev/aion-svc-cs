using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Aion.Core;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
using Aion.Util;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Serilog.Events;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;
using Xunit;

namespace Aion.Tests.Core;

public class ExecuteWorkflowTest(WorkflowExecution execution) : IClassFixture<WorkflowExecution>
{
    [Fact]
    public void CompletesSuccessfully()
    {
        var ended = execution.WhereLogger<ExecuteWorkflow>().WhereProperty(ActivityStatus.Ended).Single();

        Assert.Equal("okay", ended.Scalar<string>("activity.event"));
    }

    [Fact]
    public void ExecutesOnlyEnabledSteps()
    {
        foreach (var step in execution.Workflow.Steps)
        {
            var logs = execution.Where(e => e.ScalarEquals(("workflow.step.index", step.Index)));
            var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();
            var processes = logs.WhereLogger<StartProcess>();

            if (step.Enabled)
            {
                Assert.Contains(processes, e => e.ScalarExists("process.id"));
            }
            else
            {
                Assert.Equal("veto", ended.Scalar<string>("activity.event"));
                Assert.True(ended.ScalarEquals(ExecuteStep.Toast.WhenDisabled));
                Assert.Empty(processes);
            }
        }
    }

    [Fact]
    public void ExecutesStepsInConfiguredOrder()
    {
        var expected = execution.Workflow.Steps.Select(step => step.Index);
        var actual =
            execution
                .WhereLogger<ExecuteStep>()
                .Where(e => e.ScalarEquals(("activity.event", "init")))
                .Select(e => e.Scalar<int>("workflow.step.index"));

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CanExecuteCmd()
    {
        var stepName = Code.Empty.WithCaller().Kebab;
        var logs = execution.Where(e => e.ScalarEquals(("workflow.step.name", stepName)));
        var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();
        var output =
            logs
                .Where(e => e.ScalarExists("process.stdout"))
                .Select(e => e.Scalar<string>("process.stdout"));

        Assert.Equal("okay", ended.Scalar<string>("activity.event"));
        Assert.Contains("Hello from cmd", output);
    }

    [Fact]
    public void CanExecutePwsh()
    {
        var stepName = Code.Empty.WithCaller().Kebab;
        var logs = execution.Where(e => e.ScalarEquals(("workflow.step.name", stepName)));
        var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();
        var output =
            logs
                .Where(e => e.ScalarExists("process.stdout"))
                .Select(e => e.Scalar<string>("process.stdout"));

        Assert.Equal("okay", ended.Scalar<string>("activity.event"));
        Assert.Contains("Hello from pwsh", output);
    }

    [Fact]
    public void CanPassArguments()
    {
        // TODO: Revisit the repeated step queries once we have more examples.
        var stepName = Code.Empty.WithCaller().Kebab;
        var logs = execution.Where(e => e.ScalarEquals(("workflow.step.name", stepName)));
        var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();
        var output =
            logs
                .Where(e => e.ScalarExists("process.stdout"))
                .Select(e => e.Scalar<string>("process.stdout"));

        Assert.Equal("okay", ended.Scalar<string>("activity.event"));
        Assert.Contains("Message: hello-from-aion", output);
    }

    [Fact]
    public void CanResolveNestedVariables()
    {
        var stepName = Code.Empty.WithCaller().Kebab;
        var step = execution.Workflow.Steps.Single(s => s.Name == stepName);
        var logs = execution.WhereProperty(("workflow.step.name", stepName));
        var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();
        var output =
            logs
                .Where(e => e.ScalarExists("process.stdout"))
                .Select(e => e.Scalar<string>("process.stdout"));

        Assert.Equal("okay", ended.Scalar<string>("activity.event"));
        Assert.Contains($"Message: one/integration/complete/{stepName}/{step.Index}", output);
    }

    [Fact]
    public void CanUseEnvironmentVariables()
    {
        var stepName = Code.Empty.WithCaller().Kebab;
        var logs = execution.Where(e => e.ScalarEquals(("workflow.step.name", stepName)));
        var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();
        var output =
            logs
                .Where(e => e.ScalarExists("process.stdout"))
                .Select(e => e.Scalar<string>("process.stdout"));

        Assert.Equal("okay", ended.Scalar<string>("activity.event"));
        Assert.Contains("NPC mode: Default-aion-1", output);
    }

    [Fact]
    public void CanResolveBuiltInVariables()
    {
        var stepName = Code.Empty.WithCaller().Kebab;
        var step = execution.Workflow.Steps.Single(s => s.Name == stepName);
        var logs = execution.Where(e => e.ScalarEquals(("workflow.step.name", stepName)));
        var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();
        var output =
            logs
                .Where(e => e.ScalarExists("process.stdout"))
                .Select(e => e.Scalar<string>("process.stdout"))
                .ToArray();

        Assert.Equal("okay", ended.Scalar<string>("activity.event"));

        Assert.Contains("Repository.Name=aion-1", output);
        Assert.Contains($"Repository.Path={SlashPath.Sanitize(execution.Repository.Path)}", output);

        Assert.Contains("Workflow.Name=integration/complete", output);
        Assert.Contains("Workflow.Mode=Default", output);

        Assert.Contains($"Step.Name={stepName}", output);
        Assert.Contains($"Step.Index={step.Index}", output);

        Assert.Contains($"Trace.Id={ended.TraceId}", output);
        Assert.Contains($"Trace.SpanId={ended.SpanId}", output);
    }

    [Fact]
    public void DetectsNonZeroExitCode()
    {
        var stepName = Code.Empty.WithCaller().Kebab;
        var logs = execution.Where(e => e.ScalarEquals(("workflow.step.name", stepName)));
        var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();
        var process = logs.WhereLogger<StartProcess>().WhereProperty(ActivityStatus.Ended).Single();

        Assert.Equal(1, process.Scalar<int>("process.exit_code"));
        Assert.Equal("fail", ended.Scalar<string>("activity.event"));
    }

    [Fact]
    public void EnforcesTimeout()
    {
        var stepName = Code.Empty.WithCaller().Kebab;
        var logs = execution.Where(e => e.ScalarEquals(("workflow.step.name", stepName)));
        var ended = logs.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).Single();

        Assert.Equal("halt", ended.Scalar<string>("activity.event"));
        Assert.True(ended.ScalarEquals(ExecuteStep.Toast.WhenTimeout));
    }

    [Fact]
    public void ContinuesDespiteFailedSteps()
    {
        var ended = execution.WhereLogger<ExecuteStep>().WhereProperty(ActivityStatus.Ended).ToArray();
        var failed = ended.Single(e => e.ScalarEquals(("workflow.step.name", "detects-non-zero-exit-code")));
        var timedOut = ended.Single(e => e.ScalarEquals(("workflow.step.name", "enforces-timeout")));
        var completed = ended.Single(e => e.ScalarEquals(("workflow.step.name", "ends-before-timeout")));

        Assert.Equal("fail", failed.Scalar<string>("activity.event"));
        Assert.True(timedOut.ScalarEquals(ExecuteStep.Toast.WhenTimeout));
        Assert.Equal("okay", completed.Scalar<string>("activity.event"));
        Assert.True(Array.IndexOf(ended, failed) < Array.IndexOf(ended, completed));
        Assert.True(Array.IndexOf(ended, timedOut) < Array.IndexOf(ended, completed));
    }
}

/// <summary>Records one workflow execution for all facts in the test class.</summary>
public sealed class WorkflowExecution : IAsyncLifetime, IReadOnlyList<LogEvent>
{
    private TestWebApplication TestApp { get; } = new();

    private LogEventBuffer ExecutionLog { get; } = new();

    public WorkflowConfig Workflow { get; private set; } = null!;

    public Repository Repository { get; private set; } = null!;

    public int Count => ExecutionLog.Count;

    public LogEvent this[int index] => ExecutionLog[index];

    public async ValueTask InitializeAsync()
    {
        using var scope = TestApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        var executeWorkflow = scope.ServiceProvider.GetRequiredService<ExecuteWorkflow>();
        using var subscription = scope.ObservableSink.Subscribe(ExecutionLog);

        Repository = scope.ServiceProvider.GetRequiredService<IOptions<SchedulerOptions>>().Value.Repository;
        Workflow = Assert.NotNull(await loadWorkflow.Config("integration/complete"));
        await executeWorkflow.WhenEnabled(Workflow);
    }

    public ValueTask DisposeAsync() => TestApp.DisposeAsync();

    public IEnumerator<LogEvent> GetEnumerator() => ExecutionLog.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
