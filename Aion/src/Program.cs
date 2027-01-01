using System;
using System.Diagnostics;
using Aion.Apps.Api;
using Aion.Apps.Daemon;
using Aion.Core;
using Aion.Core.Downtimes;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
using Aion.Util;
using Aion.Util.Dotnet;
using Aion.Util.Mvc;
using Aion.Util.Quartz.TriggerListeners;
using Aion.Util.Serilog;
using Aion.Util.Serilog.Enriching;
using Aion.Util.Specs;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Quartz.Diagnostics;
using Serilog;
using Wiretap.Core;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Util;
using ExecuteStep = Aion.Core.ExecuteStep;

// note: Aion also consumes its own log events to evaluate workflow configurations,
// determine activity outcomes and construct API responses. Suppressing these events
// at the root logger would therefore change application behavior. Filters intended
// only to reduce diagnostic output belong on the individual output loggers.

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

builder.Services.AddSingleton<InspectWorkflow>();
builder.Services.AddSingleton<ISpec<WorkflowConfig>, WorkflowCron>();
builder.Services.AddSingleton<ISpec<WorkflowConfig>, WorkflowVariables>();
builder.Services.AddSingleton<ISpec<WorkflowConfig>, WorkflowSteps>();
builder.Services.AddSingleton<ISpec<WorkflowConfigDefault>, WorkflowVariables>();
builder.Services.AddSingleton<ISpec<StepConfig>, StepFileName>();
builder.Services.AddSingleton<ISpec<StepConfig>, StepArguments>();
builder.Services.AddSingleton<ISpec<StepConfig>, StepEnvironment>();
builder.Services.AddSingleton<ISpec<StepConfig>, StepTimeout>();

builder.Services.AddSingleton<ScheduleWorkflow>();
builder.Services.AddSingleton<SearchRepository>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<LoadFile>();
builder.Services.AddSingleton<LoadWorkflow>();
builder.Services.AddSingleton<ConfigureWorkflow>();
builder.Services.AddSingleton<RenderTemplate>();
builder.Services.AddSingleton<RenderWorkflow>();
builder.Services.AddSingleton<ExecuteWorkflow>();
builder.Services.AddSingleton<ExecuteStep>();
builder.Services.AddSingleton<StartProcess>();
builder.Services.AddSingleton<KillProcess>();
builder.Services.AddSingleton<GetWorkflowDiagnostics>();
builder.Services.AddSingleton<CreateLogger>();
builder.Services.AddSingleton<SubscribeWorkflowLogger>();

builder.Services.AddSingleton<GetDowntimes>();
builder.Services.AddSingleton<LockRepository>();
builder.Services.AddSingleton<SaveFile>();
builder.Services.AddSingleton<DeleteFile>();
builder.Services.AddSingleton<SetDowntimes>();
builder.Services.AddSingleton<EndDowntimes>();

// meta: Quartz roots each firing in a new trace, but only creates the activity when someone listens.
// Request propagation alone so Wiretap and external processes share that trace without an exporter.
// https://www.quartz-scheduler.net/apidoc/4.x/api/Quartz.QuartzSchedulerOptions.html#Quartz_QuartzSchedulerOptions_PropagateTraceContext
// https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.activitysamplingresult
using var quartzListener = new ActivityListener
{
    ShouldListenTo = source => source.Name == QuartzInstrumentation.ActivitySourceName,
    Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
        options.Name == OperationName.Job.Execute
            ? ActivitySamplingResult.PropagationData
            : ActivitySamplingResult.None
};
ActivitySource.AddActivityListener(quartzListener);

builder.Services.AddQuartz(configure =>
{
    // Ask running jobs to cancel before the hosted service waits for their cleanup.
    // https://www.quartz-scheduler.net/docs/4.x/operations/shutdown/
    configure.ConfigureScheduler(options => options.ShutdownJobInterruption = ShutdownJobInterruption.Always);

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
builder.Services.AddExceptionHandler<HandleRequestException>();

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseExceptionHandler();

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
    logger.Wired.Metadata.LogInformation("Aion v5.0.0");
    await scope.ServiceProvider.GetRequiredService<ScheduleWorkflow>().Polling<WorkflowPollingJob>();
}

app.Run();
