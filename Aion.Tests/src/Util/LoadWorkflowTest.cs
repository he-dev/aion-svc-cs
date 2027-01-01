using System;
using System.Linq;
using System.Threading.Tasks;
using Aion.Core;
using Aion.Core.Specs;
using Aion.Data;
using Aion.Util;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Events;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Util;
using Xunit;

namespace Aion.Tests.Util;

public class LoadWorkflowTest(TestWebApplication testApp) : IClassFixture<TestWebApplication>
{
    [Fact]
    public async Task CanLoadDefaults()
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        var workflowPath = searchRepository.ForWorkflows(WorkflowPattern.Parse("**/hello-cmd")).Single();
        var workflowDefault = Assert.NotNull(await loadWorkflow.ConfigDefault(workflowPath));
        Assert.Equal("one", workflowDefault.Variables["one"].GetValue<string>());
        Assert.Equal("two", workflowDefault.Variables["two"].GetValue<string>());
        Assert.Equal("file-28-days", workflowDefault.Logger);
    }

    [Fact]
    public async Task MergesInheritedDefaultsGivingPrecedenceToTheClosestSettings()
    {
        using var scope = testApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();

        var workflow = Assert.NotNull(await loadWorkflow.Config("inheritance/parent/child/inherited"));

        Assert.Equal("one", workflow.Variables["one"].GetValue<string>());
        Assert.Equal("inheritance", workflow.Variables["FromInheritance"].GetValue<string>());
        Assert.Equal("parent", workflow.Variables["FromParent"].GetValue<string>());
        Assert.Equal("child", workflow.Variables["FromChild"].GetValue<string>());

        Assert.Equal("child", workflow.Variables["Winner"].GetValue<string>());
        Assert.Equal("inheritance-child", workflow.Logger);
    }

    [Fact]
    public async Task GivesPrecedenceToExplicitWorkflowSettings()
    {
        using var scope = testApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();

        var workflow = Assert.NotNull(await loadWorkflow.Config("inheritance/parent/child/overridden"));

        Assert.Equal("workflow", workflow.Variables["Winner"].GetValue<string>());
        Assert.Equal("file-28-days", workflow.Logger);
        Assert.Equal("child", workflow.Variables["FromChild"].GetValue<string>());
    }

    [Fact]
    public async Task RejectsWorkflowsWithoutSteps()
    {
        using var scope = testApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        var workflow = await loadWorkflow.Config("trash/missing-steps");

        Assert.Null(workflow);

        var error = Assert.Single(logEvents.WhereLogger<WorkflowSteps>());
        Assert.Equal(LogEventLevel.Error, error.Level);
        Assert.Equal("trash/missing-steps", error.Scalar<string>("config.name"));
        Assert.Equal("Missing steps", error.Scalar<string>("config.issue"));
    }

    [Fact]
    public async Task RejectsWorkflowsWithNullSteps()
    {
        using var scope = testApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        var workflow = await loadWorkflow.Config("trash/null-steps");

        Assert.Null(workflow);

        var errors = logEvents.WhereLogger<WorkflowSteps>().ToArray();
        Assert.Equal([1, 3], errors.Select(error => error.Scalar<int>("config.step.index")));
        Assert.All(errors, error =>
        {
            Assert.Equal(LogEventLevel.Error, error.Level);
            Assert.Equal("trash/null-steps", error.Scalar<string>("config.name"));
            Assert.Equal("Null step", error.Scalar<string>("config.issue"));
        });
    }

    [Fact]
    public async Task RejectsWorkflowsWithUnnamedSteps()
    {
        using var scope = testApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        var workflow = await loadWorkflow.Config("trash/unnamed-steps");

        Assert.Null(workflow);

        var errors = logEvents.WhereLogger<WorkflowSteps>().ToArray();
        Assert.Equal([1, 2], errors.Select(error => error.Scalar<int>("config.step.index")));
        Assert.All(errors, error =>
        {
            Assert.Equal(LogEventLevel.Error, error.Level);
            Assert.Equal("trash/unnamed-steps", error.Scalar<string>("config.name"));
            Assert.Equal("Missing step name", error.Scalar<string>("config.issue"));
        });
    }

    [Fact]
    public async Task RejectsWorkflowsWithDuplicateStepNames()
    {
        using var scope = testApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        var workflow = await loadWorkflow.Config("trash/duplicate-step-names");

        Assert.Null(workflow);

        var error = Assert.Single(logEvents.WhereLogger<WorkflowSteps>());
        Assert.Equal(LogEventLevel.Error, error.Level);
        Assert.Equal("trash/duplicate-step-names", error.Scalar<string>("config.name"));
        Assert.Equal("Duplicate step names", error.Scalar<string>("config.issue"));
        Assert.Equal(["Download", "DOWNLOAD", "download"], error.Sequence<string>("config.step.names"));
        Assert.Equal([0, 2, 3], error.Sequence<int>("config.step.indices"));
    }

    [Fact]
    public async Task RejectsWorkflowsWithDuplicateVariableNames()
    {
        using var scope = testApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        var workflow = await loadWorkflow.Config("trash/duplicate-variable-names");

        Assert.Null(workflow);

        var error = Assert.Single(logEvents.WhereLogger<WorkflowVariables>());
        Assert.Equal(LogEventLevel.Error, error.Level);
        Assert.Equal("trash/duplicate-variable-names", error.Scalar<string>("config.name"));
        Assert.Equal("Duplicate variable names", error.Scalar<string>("config.issue"));
        Assert.Equal(["CUSTOMERID", "CustomerId", "customerId"], error.Sequence<string>("config.variable.names").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task RejectsWorkflowsWithDuplicateEnvironmentVariableNames()
    {
        using var scope = testApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        var workflow = await loadWorkflow.Config("trash/duplicate-environment-variable-names");

        Assert.Null(workflow);

        var error = Assert.Single(logEvents.WhereLogger<StepEnvironment>());
        Assert.Equal(LogEventLevel.Error, error.Level);
        Assert.Equal("trash/duplicate-environment-variable-names", error.Scalar<string>("config.name"));
        Assert.Equal("Duplicate environment variable names", error.Scalar<string>("config.step.issue"));
        Assert.Equal("first", error.Scalar<string>("config.step.name"));
        Assert.Equal(0, error.Scalar<int>("config.step.index"));
        Assert.Equal(["REGION", "Region", "region"], error.Sequence<string>("config.step.environment.names").Order(StringComparer.Ordinal));
    }
}
