using System;
using System.Collections.Immutable;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Aion.Core.Downtimes;
using Aion.Data;
using Aion.Util.Serilog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Serilog.Events;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Extensions.Serilog.Util;

namespace Aion.Apps.Api;

public static class DowntimesEndpoint
{
    public static void MapDowntimes(this WebApplication app)
    {
        var api = app.MapGroup("api");
        api.MapPost("downtimes", GetDowntimes);
        api.MapPost("downtimes:start", Start);
        api.MapPost("downtimes:end", EndNow);
    }

    private static async Task<IResult> GetDowntimes([AsParameters] DowntimeRequest<GetDowntimes> request)
    {
        var subscription =
            request.ObservableSink
                .ForCurrentTrace()
                .Where(e => e.LoggerIs<GetDowntimes>() && e.Level >= LogEventLevel.Error && e.ScalarExists("workflow.name"))
                .SubscribeBuffer(out var logEvents);

        IImmutableList<Downtime> downtimes;
        using (subscription)
        {
            downtimes = await request.Operation.Where(WorkflowPattern.Any);
        }

        return Results.Ok(new
        {
            Downtimes =
                from downtime in downtimes
                orderby downtime.EndsOnUtc descending, downtime.Duration descending
                select new
                {
                    Workflow = downtime.Name,
                    downtime.SearchPattern,
                    StartsOn = downtime.StartsOnUtc.ToLocalTime(),
                    EndsOn = downtime.EndsOnUtc.ToLocalTime(),
                    downtime.Duration,
                    downtime.Remaining,
                    Status = downtime.Status.ToString()
                },
            Errors =
                from e in logEvents
                select new
                {
                    Workflow = e.Scalar<string>("workflow.name"),
                    Error = e.Exception?.Message ?? e.RenderMessage()
                }
        });
    }

    private static async Task<IResult> Start([AsParameters] DowntimeRequest<SetDowntimes> request, [FromBody] DowntimeStartBody body)
    {
        var downtime = body.ToWorkflowDowntime();
        var subscription =
            request.ObservableSink
                .ForCurrentTrace()
                .Where(e => e.LoggerIs<SetDowntimes>() && e.ScalarExists("workflow.name"))
                .SubscribeBuffer(out var logEvents);

        using (subscription)
        {
            await request.Operation.Where(WorkflowPattern.Parse(body.Pattern), downtime);
        }

        return Results.Accepted($"/api/downtimes", new
        {
            Downtime = new
            {
                StartsOn = downtime.StartsOnUtc.ToLocalTime(),
                EndsOn = downtime.EndsOnUtc.ToLocalTime(),
                downtime.Duration,
                downtime.Remaining,
                Status = downtime.Status.ToString()
            },
            Locks =
                from e in logEvents
                select new
                {
                    Workflow = e.Scalar<string>("workflow.name"),
                    Error = e.Exception?.Message
                }
        });
    }

    private static async Task<IResult> EndNow([AsParameters] DowntimeRequest<EndDowntime> request, [FromBody] DowntimeEndNowBody? body)
    {
        var downtimes = await request.Operation.Where(WorkflowPattern.Parse(body?.Pattern));
        return Results.Ok(new
        {
            pattern = body?.Pattern,
            downtimes =
                from downtime in downtimes
                orderby downtime.Remaining descending, downtime.Duration descending
                select new
                {
                    downtime.SearchPattern,
                    StartsOn = downtime.StartsOnUtc.ToLocalTime(),
                    EndsOn = downtime.EndsOnUtc.ToLocalTime(),
                    downtime.Duration,
                }
        });
    }
}

public readonly record struct DowntimeRequest<TOperation>(
    TOperation Operation,
    ObservableSink ObservableSink
) where TOperation : class;

public record DowntimeStartBody
{
    public string Pattern { get; init; } = null!;
    public TimeSpan? Wait { get; init; }
    public DateTime? StartsOn { get; init; }
    public TimeSpan? Duration { get; init; }
    public DateTime? EndsOn { get; init; }

    public Downtime ToWorkflowDowntime()
    {
        var startsOnUtc =
            StartsOn?.ToUniversalTime()
            ?? DateTimeOffset.UtcNow + Wait
            ?? throw new DowntimeMustSpecifyStart();

        var endsOnUtc =
            EndsOn?.ToUniversalTime()
            ?? startsOnUtc + Duration
            ?? throw new DowntimeMustSpecifyEnd();

        return Downtime.At(Pattern, startsOnUtc, endsOnUtc);
    }
}

public record DowntimeEndNowBody
{
    public string Pattern { get; init; } = null!;
}
