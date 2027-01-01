using System;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Aion.Apps.Daemon;
using Aion.Core;
using Aion.Data;
using Aion.Util.Serilog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Serilog.Events;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Util;
using WorkflowPattern = Aion.Data.WorkflowPattern;

namespace Aion.Apps.Api;

public static class WorkflowsEndpoint
{
    private const string MessageTemplate = "{Level:u3} {Message}";

    public static void MapWorkflows(this WebApplication app)
    {
        var api = app.MapGroup("api");
        api.MapGet("workflows/{**path}", GetWorkflows);
        api.MapPost("workflows:start-now", StartNow);
        api.MapPost("workflows:start-in", StartIn);
        api.MapPost("workflows:start-at", StartAt);
        api.MapPost("workflows:sync", Synchronize);
    }

    private static async Task<IResult> GetWorkflows(GetWorkflowDiagnostics getWorkflowDiagnostics, [FromRoute] string? path, [FromBody] WorkflowQuery? body)
    {
        if (path is not null)
        {
            var workflow = await getWorkflowDiagnostics.Where(WorkflowPattern.Exact(path)).SingleOrDefaultAsync();
            return workflow is null ? Results.NotFound() : Results.Ok(workflow);
        }

        var workflows = await getWorkflowDiagnostics.Where(WorkflowPattern.Parse(body?.Pattern)).ToListAsync();
        return Results.Ok(workflows);
    }

    private static async Task<IResult> StartNow([AsParameters] ScheduleRequest parameters, [FromBody] WorkflowStartNowBody body)
    {
        using var unsubscribe = parameters.ObservableSink.ForCurrentTrace().Where(e => e.LoggerIs<ScheduleWorkflow>()).SubscribeBuffer(out var logEvents);
        await parameters.ScheduleWorkflow.Custom<WorkflowCustomJob>(WorkflowPattern.Parse(body.Pattern), new WorkflowOverride
        {
            StartAt = DateTimeOffset.UtcNow,
            Steps = body.Steps
        });
        var log = logEvents.Select(e => e.Format(MessageTemplate));
        return Results.Accepted($"/api/workflows", new { log });
    }

    private static async Task<IResult> StartIn([AsParameters] ScheduleRequest parameters, [FromBody] WorkflowStartInBody body)
    {
        using var unsubscribe = parameters.ObservableSink.ForCurrentTrace().SubscribeBuffer(out var logEvents);
        await parameters.ScheduleWorkflow.Custom<WorkflowCustomJob>(WorkflowPattern.Parse(body.Pattern), new WorkflowOverride
        {
            StartAt = DateTimeOffset.UtcNow + body.Wait,
            Steps = body.Steps
        });

        return Results.Accepted($"/api/workflows", new { events = logEvents.WhereLogger<ScheduleWorkflow>().Format(MessageTemplate) });
    }

    private static async Task<IResult> StartAt([AsParameters] ScheduleRequest parameters, [FromBody] WorkflowStartAtBody body)
    {
        using var unsubscribe = parameters.ObservableSink.ForCurrentTrace().Where(e => e.LoggerIs<ScheduleWorkflow>()).SubscribeBuffer(out var logEvents);
        await parameters.ScheduleWorkflow.Custom<WorkflowCustomJob>(WorkflowPattern.Parse(body.Pattern), new WorkflowOverride
        {
            StartAt = body.WhenUtc,
            Steps = body.Steps
        });

        var log = logEvents.Select(e => e.Format(MessageTemplate));
        return Results.Accepted($"/api/workflows", new { log });
    }

    private static async Task<IResult> Synchronize([AsParameters] ScheduleRequest parameters)
    {
        using var unsubscribe =
            parameters
                .ObservableSink
                .ForCurrentTrace()
                .Where(e => e.Level >= LogEventLevel.Information)
                .SubscribeBuffer(out var logEvents);

        await parameters.ScheduleWorkflow.Default<WorkflowDefaultJob>(WorkflowPattern.Any);

        var results = logEvents.GroupBy
        (
            e => e.ScalarOrDefault<string>("workflow.name") ?? "(other)",
            e => e, (workflow, events) => new { workflow, events = events.Select(e => e.Format(MessageTemplate)).ToList() }
        ).ToList();

        return Results.Ok(results);
    }
}

public struct ScheduleRequest
{
    public ObservableSink ObservableSink { get; init; }
    public ScheduleWorkflow ScheduleWorkflow { get; init; }
}

public record WorkflowQuery
{
    public string Pattern { get; init; } = null!;
}

public record WorkflowStartNowBody : WorkflowQuery
{
    public string[] Steps { get; init; } = [];
}

public record WorkflowStartInBody : WorkflowQuery
{
    public TimeSpan Wait { get; init; }
    public string[] Steps { get; init; } = [];
}

// note: Does not validate the input because the scheduler does that already.
public record WorkflowStartAtBody : WorkflowQuery
{
    public DateTime When { get; init; }
    public string[] Steps { get; init; } = [];

    public DateTimeOffset WhenUtc => When.ToUniversalTime();
}
