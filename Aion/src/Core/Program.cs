using System;
using Aion.Core.Hello.Endpoints;
using Aion.Core.Hello.Jobs;
using Aion.Core.Story.Downtimes;
using Aion.Core.Story.Workflows;
using Aion.Data;
using Aion.Data.Scheduler;
using Aion.Util;
using Aion.Util.Dotnet;
using Aion.Util.Quartz.TriggerListeners;
using Aion.Util.Serilog;
using Aion.Util.Serilog.Enriching;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Serilog;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Util;
using ExecuteStep = Aion.Core.Story.Workflows.ExecuteStep;

var builder = WebApplication.CreateBuilder(args);


// Add services to the container.
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.ConfigureFromSection<SchedulerOptions>(builder.Configuration);
builder.Services.AddSingleton<IValidateOptions<SchedulerOptions>, SchedulerOptionsValidation>();
builder.Services.AddSingleton<IPostConfigureOptions<SchedulerOptions>, SchedulerOptionsPostConfigure>();
builder.Services.AddSingleton<ObservableSink>();


builder
    .Configuration
    .AddJsonFile("appsettings.Scheduler.json", optional: false, reloadOnChange: true)
    .AddJsonFile("appsettings.Serilog.json", optional: true, reloadOnChange: true)
    .AddCommandLine(args);

builder
    .Logging
    .ClearProviders();

builder
    .Host
    .UseSerilog((context, services, configuration) =>
    {
        //var schedulerOptions = services.GetRequiredService<IOptions<SchedulerOptions>>().Value;

        // note: Main loggers are filtered in the appsettings.Serilog.json as there is no way to set up these filters here.
        // See https://github.com/serilog/serilog-expressions for all filter expressions.

        configuration
            .ReadFrom.Configuration(context.Configuration)
            .Enrich.FromLogContext()
            .Destructure.ByTransforming<ActivityToast>(toast => toast.Value.ToLowerInvariant())
            //.Destructure.ByTransforming<TimeSpan>(timeSpan => (int)timeSpan.TotalMilliseconds)
            .Enrich.With<EnrichLogEventWithActivity>()
            //.Enrich.With(new EnrichLogEventWithDuration(ts => (int)ts.TotalMilliseconds))
            .WriteTo.Sink(services.GetRequiredService<ObservableSink>());
        // meta: Prevents overwriting Serilog's internal static Log.Logger
        // that otherwise will fuck up tests with multiple parallel hosts.
        // note: This is by far one of the dumbest parameter names with an even dumber docstring.
    }, preserveStaticLogger: true);

// note: Currently not used anywhere.
//builder.Services.AddSingleton(x => x.GetRequiredService<IHostEnvironment>().ContentRootFileProvider);

builder.Services.AddScoped<WorkflowDefaultJob>();
builder.Services.AddScoped<WorkflowPollingJob>();

builder.Services.AddSingleton<ValidateWorkflow>();
builder.Services.AddSingleton<ScheduleWorkflow>();
builder.Services.AddSingleton<FindWorkflows>();
builder.Services.AddSingleton<LoadWorkflow>();
builder.Services.AddSingleton<ExecuteWorkflow>();
builder.Services.AddSingleton<ExecuteStep>();
builder.Services.AddSingleton<ExecuteProcess>();
builder.Services.AddSingleton<GetWorkflowDiagnostics>();
builder.Services.AddSingleton<CreateLogger>();

builder.Services.AddSingleton<GetDowntimes>();
builder.Services.AddSingleton<StartDowntime>();
builder.Services.AddSingleton<EndDowntime>();

builder.Services.AddQuartz(configure =>
{
    configure.AddTriggerListener<PauseWorkflowPollingWhenDisabled>(PauseWorkflowPollingWhenDisabled.Matchers);
    //configure.AddTriggerListener<WorkflowCannotExecuteDuringDowntime>(GroupMatcher<TriggerKey>.GroupStartsWith(nameof(WorkflowExecutionJob)));

    configure.UseInMemoryStore(options =>
    {
        // note: The docs say that the default is 1 minute.
        options.MisfireThreshold = TimeSpan.FromMinutes(2);
    });
});


builder.Services.AddQuartzHostedService(options =>
{
    var schedulerOptions = builder.Configuration.GetRequiredSection("Scheduler").Get<SchedulerOptions>()!;

    options.AwaitApplicationStarted = true;
    options.WaitForJobsToComplete = true;
    options.StartDelay = schedulerOptions.StartDelay;
});



builder.Services.AddProblemDetails();
//builder.Services.AddExceptionHandler<WorkflowNotExecutableExceptionHandler>();

var app = builder.Build();

//app.UseExceptionHandler();
app.UseSerilogRequestLogging();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.MapWorkflows();
app.MapSchedules();
app.MapDowntimes();

using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    logger.With.Metadata.LogInformation("Aion v5.0.0");
    await scope.ServiceProvider.GetRequiredService<ScheduleWorkflow>().Polling<WorkflowPollingJob>();
}

app.Run();
