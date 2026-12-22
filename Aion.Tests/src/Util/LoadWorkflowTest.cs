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
        var workflowDefault = await loadWorkflow.ConfigDefault(workflowPath);
        Assert.NotNull(workflowDefault);
        Assert.Equal("one", workflowDefault.Variables["one"]);
        Assert.Equal("two", workflowDefault.Variables["two"]);
        Assert.Equal("file-28-days", workflowDefault.Logger);
    }
}