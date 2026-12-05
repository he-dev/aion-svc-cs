using Microsoft.AspNetCore.Builder;

namespace Aion.Core.Hello.Endpoints;

public static class SchedulesEndpoint
{
    public static void MapSchedules(this WebApplication app)
    {
        //var workflows = app.MapGroup("api").AddEndpointFilter<EnsureProfileExists>();
        //var api = app.MapGroup("api");
        //api.MapGet("schedules/{mode}", GetSchedules);
    }

    // private static async Task<IResult> GetSchedules(GetWorkflowTriggers getWorkflowTriggers, WorkflowMode mode, [FromQuery(Name = "q")] string? workflowFilter)
    // {
    //     var triggers = await getWorkflowTriggers.Where(WorkflowMode.Default, "asdf").ToListAsync();
    //
    //     // meta: Keep it stable.
    //     var utcNow = DateTimeOffset.UtcNow;
    //     return Results.Ok(new
    //     {
    //         //profile = profileName,
    //         pattern = workflowFilter,
    //         schedules =
    //             from trigger in triggers
    //             where trigger.JobKey.Name.IsLike(workflowFilter)
    //             let next = ((ICronTrigger)trigger).FiresAt(utcNow).Take(3)
    //             orderby next.FirstOrDefault()
    //             select new
    //             {
    //                 workflow = trigger.JobDataMap.GetString(nameof(WorkflowPath)),
    //                 cron = ((ICronTrigger)trigger).CronExpressionString,
    //                 next
    //             }
    //     });
    // }
}