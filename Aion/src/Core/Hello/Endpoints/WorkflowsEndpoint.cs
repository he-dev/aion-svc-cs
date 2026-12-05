using System;
using System.Linq;
using System.Threading.Tasks;
using Aion.Core.Hello.Jobs;
using Aion.Core.Story.Workflows;
using Aion.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Data;

namespace Aion.Core.Hello.Endpoints;

public static class WorkflowsEndpoint
{
    public static void MapWorkflows(this WebApplication app)
    {
        //var workflows = app.MapGroup("api/profiles/{profileName}").AddEndpointFilter<EnsureProfileExists>();
        var api = app.MapGroup("api");
        api.MapGet("workflows", GetWorkflows);
        api.MapPost("workflows:start-now", StartNow);
        api.MapPost("workflows:start-in", StartIn);
        api.MapPost("workflows:start-at", StartAt);
        api.MapPost("workflows:sync", Synchronize);
    }

    private static async Task<IResult> GetWorkflows(GetWorkflowDiagnostics getWorkflowDiagnostics, [FromBody] WorkflowQuery? body)
    {
        var workflows = await getWorkflowDiagnostics.Where(WorkflowPattern.Parse(body?.Pattern)).ToListAsync();
        return Results.Ok(workflows);
    }

    private static async Task<IResult> StartNow([AsParameters] ScheduleRequest parameters, [FromBody] WorkflowStartNowBody body)
    {
        using var unsubscribe = parameters.ForkLogging.IntoMemory(out var inMemoryFork);
        await parameters.ScheduleWorkflow.AsOnce<WorkflowCustomJob>(WorkflowPattern.Parse(body.Pattern), new WorkflowOverride
        {
            StartAt = DateTimeOffset.UtcNow,
            Steps = body.Steps
        });
        var log = inMemoryFork.WhereLogger<ScheduleWorkflow>().Format("{Level:u3} [{activity.event}] {Message:j}");
        return Results.Accepted($"/api/workflows", new { log });
    }

    private static async Task<IResult> StartIn([AsParameters] ScheduleRequest parameters, [FromBody] WorkflowStartInBody body)
    {
        using var unsubscribe = parameters.ForkLogging.IntoMemory(out var inMemoryFork);
        await parameters.ScheduleWorkflow.AsOnce<WorkflowCustomJob>(WorkflowPattern.Parse(body.Pattern), new WorkflowOverride
        {
            StartAt = DateTimeOffset.UtcNow + body.Wait,
            Steps = body.Steps
        });

        return Results.Accepted($"/api/workflows", new { events = inMemoryFork.WhereLogger<ScheduleWorkflow>().Format("{Level:u3} [{activity.event}] {Message:j}") });
    }

    private static async Task<IResult> StartAt([AsParameters] ScheduleRequest parameters, [FromBody] WorkflowStartAtBody body)
    {
        var inMemoryFork = new InMemoryFork();
        using var unsubscribe = parameters.ForkLogging.Into(inMemoryFork);
        await parameters.ScheduleWorkflow.AsOnce<WorkflowCustomJob>(WorkflowPattern.Parse(body.Pattern), new WorkflowOverride
        {
            StartAt = body.WhenUtc,
            Steps = body.Steps
        });

        return Results.Accepted("/api/workflows", new { });
    }

    private static async Task<IResult> Synchronize([AsParameters] ScheduleRequest parameters)
    {
        using var unsubscribe = parameters.ForkLogging.IntoMemory(out var inMemoryFork);

        await parameters.ScheduleWorkflow.AsCron<WorkflowDefaultJob>(WorkflowPattern.Any);

        var results =
            inMemoryFork
                .WhereMin(LogLevel.Information)
                .GroupBy
                (
                    e => e.ScalarOrDefault<string>("workflow.name") ?? "(other)",
                    e => e, (workflow, events) => new { workflow, events = events.Format("[{Level:u3}] {Message:j}").ToList() }
                )
                .ToList();

        return Results.Ok(results);
    }
}

public struct ScheduleRequest
{
    public ForkLogging ForkLogging { get; init; }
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