using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Wiretap.Extensions.Serilog.Core;

namespace Aion.Tests;

// ReSharper disable once ClassNeverInstantiated.Global
public sealed class TestWebApplication : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            // Let the host initialize Quartz without firing triggers until a test explicitly starts it.
            // https://www.quartz-scheduler.net/apidoc/4.x/api/Quartz.QuartzHostedServiceOptions.html#Quartz_QuartzHostedServiceOptions_AutoStart
            services.PostConfigure<QuartzHostedServiceOptions>(options => options.AutoStart = false);
        });
    }
}

public static class ServiceScopeExtensions
{
    extension(IServiceScope scope)
    {
        public ObservableSink ObservableSink => scope.ServiceProvider.GetRequiredService<ObservableSink>();
    }
}
