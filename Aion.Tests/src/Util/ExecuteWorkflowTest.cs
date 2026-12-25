using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Aion.Core;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Util;
using Microsoft.Extensions.DependencyInjection;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Util;
using Xunit;

namespace Aion.Tests.Util;

public class ExecuteWorkflowTest(TestWebApplication testApp) : IClassFixture<TestWebApplication>
{
    [Fact]
    public async Task CanRenderVariables()
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        var executeWorkflow = scope.ServiceProvider.GetRequiredService<ExecuteWorkflow>();
        using var unsubscribeFork = scope.ObservableSink.SubscribeBuffer(out var logs);

        var workflowPath = searchRepository.ForWorkflows(WorkflowPattern.Parse("**/variables")).Single();
        var workflow = await loadWorkflow.Config(workflowPath);
        await executeWorkflow.WhenEnabled(workflow!, WorkflowMode.Default);

        var stepLogs = logs.WhereLogger<ExecuteStep>();
        var toast = stepLogs.Single(e => e.ScalarExists("workflow.step.file_name"));
        var arguments = toast.Sequence<string>("workflow.step.arguments").ToList();

        Assert.Equal(8, arguments.Count);
        Assert.Equal("one", arguments[0]);
        Assert.Equal("aion-1", arguments[1]);
        Assert.Equal("tests/variables", arguments[2]);
        Assert.Equal("Default", arguments[3]);
        Assert.Equal("0", arguments[4]);
        Assert.Equal("zero", arguments[5]);
        System.Diagnostics.ActivityTraceId.CreateFromString(arguments[6]);
        System.Diagnostics.ActivitySpanId.CreateFromString(arguments[7]);
    }

    [Theory]
    [MemberData(nameof(TestData))]
    public async Task CanExecuteTypicalWorkflowScenarios(string[] testCase)
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        var executeWorkflow = scope.ServiceProvider.GetRequiredService<ExecuteWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        // core: Load the template-workflow.
        var workflowPath = searchRepository.ForWorkflows(WorkflowPattern.Parse("tests/hello")).Single();
        var workflow = Assert.NotNull(await loadWorkflow.Config(workflowPath));

        // core: Apply the testCase to the workflow.
        workflow = workflow with { Steps = [.. testCase.Select(StepConfigTest.Parse)] };

        // core: Parse the expected results for the testCase.
        var expected = testCase.Select(ExpectedStepResult.Parse).ToList();

        await executeWorkflow.WhenEnabled(workflow, WorkflowMode.Default);

        // core: Assert it's executing in the default-mode.
        logEvents
            .WhereLogger<ExecuteWorkflow>()
            .WhereProperty(ActivityStatus.Ended)
            //.WhereProperty(ExecuteWorkflow.Branch.WhenDefaultSteps)
            .Single();

        var stepBranches =
            logEvents
                .WhereLogger<ExecuteStep>()
                .WhereProperty(ActivityStatus.Ended)
                .Select(e => e.Scalar<string>(ActivityBranch.Name))
                .ToList();

        // core: Compare the results.
        Assert.Equal(expected.Select(x => x.Branch.Value), stepBranches);
    }

    public static IEnumerable<TheoryDataRow<string[]>> TestData()
    {
        yield return new(["okay"]);
        yield return new(["okay", "okay", "okay"]);
        yield return new(["skip", "long, okay", "okay"]);
        yield return new(["skip", "okay", "skip"]);
        yield return new(["fail", "long, time", "okay"]);
        yield return new(["long, time", "skip", "fail", "okay"]);
    }
}

public static class StepConfigTest
{
    public static StepConfig Parse(string options)
    {
        var config = new StepConfig
        {
            Name = options,
            Enabled = true,
            FileName = "{{ Workflow.NpcExe }}"
        };

        return options.Split(',').Aggregate(config, (current, option) => option.Trim() switch
        {
            "skip" => current with { Enabled = false },
            "okay" => current with { Arguments = [.. current.Arguments, "--exit-code 0"] },
            "fail" => current with { Arguments = [.. current.Arguments, "--exit-code 1"] },
            "long" => current with { Arguments = [.. current.Arguments, "--sleep 3"] },
            "time" => current with { Timeout = TimeSpan.FromSeconds(1) },
            _ => current
        });
    }
}

public record ExpectedStepResult
{
    public ImmutableArray<LogEventProperty> Event { get; init; } = ActivityEvent.Fail;

    public ActivityBranch Branch { get; init; } = ActivityBranch.Default;

    public TimeSpan Duration { get; init; } = TimeSpan.Zero;

    public static ExpectedStepResult Parse(string options)
    {
        return options.Split(',').Aggregate(new ExpectedStepResult(), (current, option) => option.Trim() switch
        {
            "skip" => current with { Branch = ExecuteStep.Branch.WhenDisabled },
            "okay" => current with { Branch = ActivityBranch.Default },
            "fail" => current with { Branch = ActivityBranch.Default },
            "long" => current with { Branch = ActivityBranch.Default, Duration = TimeSpan.FromSeconds(3) },
            "time" => current with { Branch = ExecuteStep.Branch.WhenTimeout, Duration = Shorter(current.Duration, TimeSpan.FromSeconds(1)) },
            _ => current
        });
    }

    private static TimeSpan Shorter(TimeSpan current, TimeSpan candidate)
    {
        return current == TimeSpan.Zero || candidate < current ? candidate : current;
    }
}