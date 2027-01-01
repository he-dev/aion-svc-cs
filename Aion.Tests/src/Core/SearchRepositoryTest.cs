using System.Linq;
using Aion.Core;
using Aion.Data;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Events;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;
using Wiretap.Extensions.Serilog.Util;
using Xunit;

namespace Aion.Tests.Core;

public class SearchRepositoryTest(TestWebApplication testApp) : IClassFixture<TestWebApplication>
{
    [Fact]
    public void FindsWorkflowByName()
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var results = searchRepository.ForWorkflows(FilePattern.Parse("**/hello-cmd"));
        Assert.Equal(1, results.Count);
        Assert.Equal("hello/hello-cmd", results.Single().Name);
    }

    [Fact]
    public void FindsWorkflowByNameWithExtension()
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var results = searchRepository.ForWorkflows(FilePattern.Parse("**/hello-npc.json"));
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

        var results = searchRepository.ForWorkflows(FilePattern.Parse("trash/duplicate"));
        Assert.Equal(0, results.Count);

        var errors = logEvents.WhereMin(LogEventLevel.Error).ToList();
        Assert.Equal(1, errors.Count);

        var workflowName = errors[0].ScalarOrDefault<string>("workflow.name");
        var workflowCount = errors[0].ScalarOrDefault<int>("workflow.count");

        Assert.Equal("trash/duplicate",  workflowName);
        Assert.Equal(2, workflowCount);
    }

    // todo: Revisit the repeated workflow lookup once the inheritance scenarios settle.
    [Fact]
    public void ReturnsDefaultsFromRootToWorkflowDirectory()
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var workflow = searchRepository.ForWorkflows(FilePattern.Parse("inheritance/parent/child/inherited")).Single();

        var defaults = searchRepository.ForDefaults(workflow.Directory).Select(path => path.Relative.Value).ToArray();

        Assert.Equal
        (
            [
                ".default.json",
                "inheritance/.default.json",
                "inheritance/parent/.default.yaml",
                "inheritance/parent/child/.default.yml"
            ],
            defaults
        );
    }

    [Fact]
    public void IgnoresDefaultsFromSiblingDirectories()
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var workflow = searchRepository.ForWorkflows(FilePattern.Parse("inheritance/parent/child/overridden")).Single();

        var defaults = searchRepository.ForDefaults(workflow.Directory).Select(path => path.Relative.Value).ToArray();

        Assert.Contains("inheritance/parent/.default.yaml", defaults);
        Assert.DoesNotContain("inheritance/sibling/.default.json", defaults);
    }

    [Fact]
    public void ReportsAmbiguousDefaultsAndKeepsUnambiguousAncestors()
    {
        using var scope = testApp.Services.CreateScope();
        var searchRepository = scope.ServiceProvider.GetRequiredService<SearchRepository>();
        var workflow = searchRepository.ForWorkflows(FilePattern.Parse("inheritance/ambiguous/inherited")).Single();
        using var unsubscribe = scope.ObservableSink.SubscribeBuffer(out var logEvents);

        var defaults = searchRepository.ForDefaults(workflow.Directory).Select(path => path.Relative.Value).ToArray();

        Assert.Equal([".default.json", "inheritance/.default.json"], defaults);

        var error = logEvents.WhereLogger<SearchRepository>().WhereMin(LogEventLevel.Error).Single();
        Assert.Equal("inheritance/ambiguous/.default", error.Scalar<string>("workflow.name"));
        Assert.Equal(2, error.Scalar<int>("workflow.count"));
    }
}
