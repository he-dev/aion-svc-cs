using System.Linq;
using Aion.Core;
using Aion.Data.Configs;
using Aion.Util;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Events;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;
using Xunit;

namespace Aion.Tests.Util;

public class ValidateWorkflowTest(TestWebApplication testApp) : IClassFixture<TestWebApplication>
{
    [Fact]
    public void EmptyDefaultIsValid()
    {
        using var scope = testApp.Services.CreateScope();
        var validateWorkflowProfile = scope.ServiceProvider.GetRequiredService<ValidateWorkflow>();
        var profile = new WorkflowConfigDefault();
        Assert.True(validateWorkflowProfile.ConfigDefault(profile));
    }

    [Fact]
    public void ExistingLoggerIsValid()
    {
        using var scope = testApp.Services.CreateScope();
        var validateWorkflowProfile = scope.ServiceProvider.GetRequiredService<ValidateWorkflow>();

        var profile = new WorkflowConfigDefault { Logger = "file-28-days" };
        Assert.True(validateWorkflowProfile.ConfigDefault(profile));
    }

    [Fact]
    public void NonExistingLoggerIsNotValid()
    {
        using var scope = testApp.Services.CreateScope();
        var validateWorkflowProfile = scope.ServiceProvider.GetRequiredService<ValidateWorkflow>();

        var logEvents = new LogEventBuffer();
        using var unsubscribe = scope.ObservableSink.Subscribe(logEvents);

        // test: This logger does not exist.
        var profile = new WorkflowConfigDefault { Logger = "fake-28-days" };
        Assert.False(validateWorkflowProfile.ConfigDefault(profile));

        var errors = logEvents.WhereMin(LogEventLevel.Error).ToList();
        Assert.Equal(1, errors.Count);

        var propertyIssue = errors[0].Scalar<string>("workflow.property.issue");
        Assert.Equal($"does not exist", propertyIssue);
    } }