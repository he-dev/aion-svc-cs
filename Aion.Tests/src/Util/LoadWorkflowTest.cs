using System.Linq;
using System.Threading.Tasks;
using Aion.Data.Configs;
using Aion.Util;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Aion.Tests.Util;

public class LoadWorkflowTest(TestWebApplication testApp) : IClassFixture<TestWebApplication>
{
    [Fact]
    public async Task CanLoadDefaults()
    {
        using var scope = testApp.BeginServicesScope();
        var findWorkflows = scope.GetRequiredService<FindWorkflows>();
        var loadWorkflow = scope.GetRequiredService<LoadWorkflow>();

        var workflowPath = findWorkflows.Where("**/hello-cmd").Single();
        var workflowDefault = await loadWorkflow.ConfigDefault(workflowPath);
        Assert.NotNull(workflowDefault);
        Assert.Equal("one", workflowDefault.Variables["one"]);
        Assert.Equal("two", workflowDefault.Variables["two"]);
        Assert.Equal("file-28-days", workflowDefault.Logger);
    }
}