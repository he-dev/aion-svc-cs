using System;
using System.Collections.Immutable;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Aion.Core.Downtimes;
using Aion.Data;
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
            downtimes = await request.Operation.Where(FilePattern.Any);
        }

        var now = DateTimeOffset.UtcNow;
        return Results.Ok(new
        {
            Downtimes =
                from downtime in downtimes
                let state = downtime.StateAt(now)
                orderby downtime.When.EndsAt descending, downtime.When.Duration descending
                select new
                {
                    Workflow = downtime.Name,
                    downtime.MatchedBy,
                    StartsAt = downtime.When.StartsAt.ToLocalTime().DateTime,
                    EndsAt = downtime.When.EndsAt.ToLocalTime().DateTime,
                    downtime.When.Duration,
                    state.Remaining,
                    Status = state.Status.ToString()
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
        var downtime = body.ToDowntime();
        var subscription =
            request.ObservableSink
                .ForCurrentTrace()
                .Where(e => e.LoggerIs<SetDowntimes>() && e.ScalarExists("workflow.name"))
                .SubscribeBuffer(out var logEvents);

        using (subscription)
        {
            await request.Operation.Where(FilePattern.Parse(body.Pattern), downtime);
        }

        var state = downtime.StateAt(DateTimeOffset.UtcNow);
        return Results.Accepted($"/api/downtimes", new
        {
            Downtime = new
            {
                StartsAt = downtime.When.StartsAt.ToLocalTime().DateTime,
                EndsAt = downtime.When.EndsAt.ToLocalTime().DateTime,
                downtime.When.Duration,
                state.Remaining,
                Status = state.Status.ToString()
            },
            Workflows =
                from e in logEvents
                select new
                {
                    Name = e.Scalar<string>("workflow.name"),
                    Error = e.Exception?.Message
                }
        });
    }

    private static async Task<IResult> EndNow([AsParameters] DowntimeRequest<EndDowntimes> request, [FromBody] DowntimeEndNowBody? body)
    {
        var subscription =
            request.ObservableSink
                .ForCurrentTrace()
                .Where(e => e.LoggerIs<EndDowntimes>() && e.ScalarExists("workflow.name"))
                .SubscribeBuffer(out var logEvents);

        using (subscription)
        {
            await request.Operation.Where(FilePattern.Parse(body?.Pattern));
        }

        return Results.Ok(new
        {
            Pattern = body?.Pattern,
            Workflows =
                from e in logEvents
                select new
                {
                    Name = e.Scalar<string>("workflow.name"),
                    Error = e.Exception?.Message
                }
        });
    }
}

public readonly record struct DowntimeRequest<TOperation>
(
    TOperation Operation,
    ObservableSink ObservableSink
) where TOperation : class;

public record DowntimeStartBody
{
    public string Pattern { get; init; } = null!;
    public TimeSpan? Wait { get; init; }
    public DateTimeOffset? StartsAt { get; init; }
    public TimeSpan? Duration { get; init; }
    public DateTimeOffset? EndsAt { get; init; }

    public Downtime ToDowntime()
    {
        var now = DateTimeOffset.Now;
        var startsAt =
            StartsAt
            ?? now + Wait
            ?? throw new DowntimeWithoutStart();

        var endsAt =
            EndsAt
            ?? startsAt + Duration
            ?? throw new DowntimeWithoutEnd();

        if (endsAt < now) throw new DowntimeDoesNotEndInTheFuture();

        return Downtime.At(Pattern, startsAt, endsAt);
    }
}

public record DowntimeEndNowBody
{
    public string Pattern { get; init; } = null!;
}