using System.Linq;
using System.Threading.Tasks;
using Aion.Core;
using Aion.Data;
using Aion.Util;
using Microsoft.Extensions.DependencyInjection;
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
        Assert.Equal("inheritance-child", workflow.Logger?.GetValue<string>());
    }

    [Fact]
    public async Task GivesPrecedenceToExplicitWorkflowSettings()
    {
        using var scope = testApp.Services.CreateScope();
        var loadWorkflow = scope.ServiceProvider.GetRequiredService<LoadWorkflow>();

        var workflow = Assert.NotNull(await loadWorkflow.Config("inheritance/parent/child/overridden"));

        Assert.Equal("workflow", workflow.Variables["Winner"].GetValue<string>());
        Assert.Equal("file-28-days", workflow.Logger?.GetValue<string>());
        Assert.Equal("child", workflow.Variables["FromChild"].GetValue<string>());
    }
}
