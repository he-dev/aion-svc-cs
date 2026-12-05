using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core.Story.Workflows;
using Aion.Data.Configs;
using Aion.Util;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;
using Xunit;
using ActivityEvent = Wiretap.Data.ActivityEvent;

namespace Aion.Tests.Util;

public class ExecuteWorkflowTest(TestWebApplication testApp) : IClassFixture<TestWebApplication>
{
    [Fact]
    public async Task CanRenderVariables()
    {
        await using var app = testApp.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                // core: Use the fake start-process to capture the process-start-info for asserting.
                services.RemoveAll<IStartProcess>();
                services.AddScoped<IStartProcess, StartProcessFake>();
            });
        });

        using var scope = app.Services.CreateScope();
        var forkLogging = scope.ServiceProvider.GetRequiredService<ForkLogging>();
        var findWorkflows = scope.ServiceProvider.GetRequiredService<FindWorkflows>();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        var executeWorkflow = scope.ServiceProvider.GetRequiredService<ExecuteWorkflow>();
        var startProcessFake = (StartProcessFake)scope.ServiceProvider.GetRequiredService<IStartProcess>();

        var inMemoryFork = new InMemoryFork();
        using var unsubscribeFork = forkLogging.Into(inMemoryFork);

        var workflowPaths = findWorkflows.Where("**/variables");
        var workflowSpec = await loadWorkflow.Config(workflowPaths.Single());
        await executeWorkflow.Invoke(workflowSpec!, []);

        var arguments = startProcessFake.Actual.Arguments.Split(' ');
        Assert.Equal(8, arguments.Length);
        Assert.Equal("one", arguments[0]);
        Assert.Equal("aion-1", arguments[1]);
        Assert.Equal("tests/variables", arguments[2]);
        Assert.Equal("Default", arguments[3]);
        Assert.Equal("0", arguments[4]);
        Assert.Equal("zero", arguments[5]);
        ActivityTraceId.CreateFromString(arguments[6]);
        ActivitySpanId.CreateFromString(arguments[7]);
    }

    [Fact]
    public async Task CanRenderVariables2()
    {
        using var scope = testApp.Services.CreateScope();
        var findWorkflows = scope.ServiceProvider.GetRequiredService<FindWorkflows>();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        var executeWorkflow = scope.ServiceProvider.GetRequiredService<ExecuteWorkflow>();
        using var unsubscribeFork = scope.ForkLogging.IntoMemory(out var inMemoryFork);

        var workflowPaths = findWorkflows.Where("**/variables");
        var workflowSpec = await loadWorkflow.Config(workflowPaths.Single());
        await executeWorkflow.Invoke(workflowSpec!, []);

        var toast = inMemoryFork.Single(ExecuteStep.Toast.StepCommandLine);
        var arguments = toast.Sequence<string>("workflow.step.arguments").ToList();

        Assert.Equal(8, arguments.Count);
        Assert.Equal("one", arguments[0]);
        Assert.Equal("aion-1", arguments[1]);
        Assert.Equal("tests/variables", arguments[2]);
        Assert.Equal("Default", arguments[3]);
        Assert.Equal("0", arguments[4]);
        Assert.Equal("zero", arguments[5]);
        ActivityTraceId.CreateFromString(arguments[6]);
        ActivitySpanId.CreateFromString(arguments[7]);
    }

    [Fact]
    public async Task CanExecuteWorkflow()
    {
        using var scope = testApp.Services.CreateScope();
        var findWorkflows = scope.ServiceProvider.GetRequiredService<FindWorkflows>();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        var executeWorkflow = scope.ServiceProvider.GetRequiredService<ExecuteWorkflow>();
        using var unsubscribeFork = scope.ForkLogging.IntoMemory(out var inMemoryFork);

        var workflowPaths = findWorkflows.Where("**/tests/one-step");
        var workflowSpec = await loadWorkflow.Config(workflowPaths.Single());
        await executeWorkflow.Invoke(workflowSpec!, []);

        //var exitCodes = inMemoryFork.WhereScalar<int>("workflow.step.exit_code", x => x == 0).ToList();
        //Assert.Equal(1, exitCodes.Count);
    }

    [Theory]
    [MemberData(nameof(TestData))]
    public async Task CanExecuteTypicalWorkflowScenarios(string[] testCase)
    {
        using var scope = testApp.Services.CreateScope();
        var findWorkflows = scope.ServiceProvider.GetRequiredService<FindWorkflows>();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        var executeWorkflow = scope.ServiceProvider.GetRequiredService<ExecuteWorkflow>();
        using var unsubscribe = scope.ForkLogging.IntoMemory(out var inMemoryFork);

        var helloPath = findWorkflows.Where("tests/hello").Single();
        var helloConfig = Assert.NotNull(await loadWorkflow.Config(helloPath));

        // core: Create a test-config from the test-case.
        var config = helloConfig with { Steps = [.. testCase.Select(StepConfigTest.Parse)] };

        // core: Create the expected results form the test-case.
        var expected = testCase.Select(ExpectedStepResult.Parse).ToList();

        await executeWorkflow.Invoke(config, []);

        inMemoryFork
            .WhereLogger<ExecuteWorkflow>()
            .Single(ExecuteWorkflow.Toast.ExecutingDefaultSteps);

        var executeStepLasts =
            inMemoryFork
                .WhereLogger<ExecuteStep>()
                .Where(ActivityEvent.Last)
                .Select(e => e.Scalar<string>(ActivityToast.Key))
                .ToList();

        Assert.Equal(expected.Select(x => x.Toast.Value), executeStepLasts);
    }

    public static IEnumerable<TheoryDataRow<string[]>> TestData()
    {
        yield return new(["okay"]);
        yield return new(["okay", "okay", "okay"]);
        yield return new(["skip", "okay, long", "okay"]);
        yield return new(["skip", "okay", "skip"]);
        yield return new(["fail", "long, time", "okay"]);
        yield return new(["okay, long, time", "skip", "fail", "okay"]);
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
    public ActivityToast Toast { get; init; } = ExecuteStep.Toast.StepComplete;

    public TimeSpan Duration { get; init; } = TimeSpan.Zero;

    public static ExpectedStepResult Parse(string options)
    {
        return options.Split(',').Aggregate(new ExpectedStepResult(), (current, option) => option.Trim() switch
        {
            "skip" => current with { Toast = ExecuteStep.Toast.StepIsDisabled },
            "okay" => current with { Toast = ExecuteStep.Toast.StepComplete },
            "fail" => current with { Toast = ExecuteStep.Toast.StepFailed },
            "long" => current with { Toast = ExecuteStep.Toast.StepComplete, Duration = TimeSpan.FromSeconds(3) },
            "time" => current with { Toast = ExecuteStep.Toast.StepTimedOut, Duration = Shorter(current.Duration, TimeSpan.FromSeconds(1)) },
            _ => current
        });
    }

    private static TimeSpan Shorter(TimeSpan current, TimeSpan candidate)
    {
        return current == TimeSpan.Zero || candidate < current ? candidate : current;
    }
}

public class StartProcessFake : IStartProcess
{
    public ProcessStartInfo Actual { get; private set; } = null!;

    public Task<bool> Invoke(ProcessStartInfo startInfo, CancellationToken cancellationToken = default)
    {
        Actual = startInfo;
        return Task.FromResult(true);
    }
}