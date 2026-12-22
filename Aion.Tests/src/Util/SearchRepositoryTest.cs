using System.Linq;
using Aion.Core;
using Aion.Data;
using Aion.Util;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog.Events;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;
using Xunit;

namespace Aion.Tests.Util;

public class SearchRepositoryTest(TestWebApplication testApp) : IClassFixture<TestWebApplication>
{
    [Fact]
    public void FindsWorkflowByName()
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var results = searchRepository.ForWorkflows(WorkflowPattern.Parse("**/hello-cmd"));
        Assert.Equal(1, results.Count);
        Assert.Equal("hello/hello-cmd", results.Single().Name);
    }

    [Fact]
    public void FindsWorkflowByNameWithExtension()
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var results = searchRepository.ForWorkflows(WorkflowPattern.Parse("**/hello-npc.json"));
        Assert.Equal(1, results.Count);
        Assert.Equal("hello/hello-npc", results.Single().Name);
    }

    [Fact]
    public void IgnoresDuplicatesButLogsThem()
    {
        using var scope = testApp.Services.CreateScope();
        var forkLogging = scope.ServiceProvider.GetRequiredService<ObservableSink>();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();

        var logEvents = new LogEventBuffer();
        using var unsubscribe = forkLogging.Subscribe(logEvents);

        var results = searchRepository.ForWorkflows(WorkflowPattern.Parse("trash/duplicate"));
        Assert.Equal(0, results.Count);

        var errors = logEvents.WhereMin(LogEventLevel.Error).ToList();
        Assert.Equal(1, errors.Count);

        var workflowName = errors[0].ScalarOrDefault<string>("workflow.name");
        var workflowCount = errors[0].ScalarOrDefault<int>("workflow.count");

        Assert.Equal("trash/duplicate",  workflowName);
        Assert.Equal(2, workflowCount);
    }
}