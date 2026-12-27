using System;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.JobInputs;
using Aion.Data.Scheduler;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class ScheduleWorkflow
(
    ILogger<ScheduleWorkflow> logger,
    IOptions<SchedulerOptions> schedulerOptions,
    ISchedulerFactory schedulerFactory,
    SearchRepository searchRepository,
    LoadWorkflow loadWorkflow
)
{
    // https://www.quartz-scheduler.net/documentation/quartz-3.x/quick-start.html

    public async Task Polling<TJob>() where TJob : IJob
    {
        var scheduler = await schedulerFactory.GetScheduler();

        try
        {
            var trigger =
                TriggerBuilder
                    .Create<TJob>()
                    .WithIdentity(group: "default://workflows", name: "polling")
                    .WithCronSchedule(schedulerOptions.Value.Polling.Cron)
                    .StartAt(DateTimeOffset.UtcNow + schedulerOptions.Value.StartDelay)
                    .Build();

            var next = await scheduler.ScheduleJob<TJob>(trigger);

            logger.Wired.Okay.LogInformation("Schedule workflow polling - {activity.event:l}: next execution at {workflow.polling.next:g}", Wired.FromScope, next);
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.LogError(ex, "Schedule workflow polling - {activity.event:l}: crashed", Wired.FromScope);
            throw new JobExecutionException(ex);
        }
    }

    /// <summary>
    ///
    /// </summary>
    /// <remarks>Logs <c>activity.branch</c>.</remarks>
    /// <param name="workflowPattern"></param>
    /// <typeparam name="TJob"></typeparam>
    public async Task Default<TJob>(WorkflowPattern workflowPattern) where TJob : IJob<WorkflowDefaultInput>
    {
        foreach (var workflowPath in searchRepository.ForWorkflows(workflowPattern))
        {
            if (await loadWorkflow.Config(workflowPath) is { } workflow)
            {
                await Default<TJob>(workflow);
            }
            else
            {
                logger.Wired.Fail.LogError("Schedule workflow {workflow.name} - {activity.event:l}: does not load", workflowPath.Name, Wired.FromScope);
            }
        }
    }

    private async Task Default<TJob>(WorkflowConfig workflow) where TJob : IJob<WorkflowDefaultInput>
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<ScheduleWorkflow>(), [ActivityStory.Baseline, ("workflow.name", workflow.Name)]);

        var scheduler = await schedulerFactory.GetScheduler();
        var cronTrigger =
            (ICronTrigger)TriggerBuilder
                .Create<TJob>()
                .WithIdentity(TriggerKey(WorkflowMode.Default, workflow.Name))
                .UsingInput(new WorkflowDefaultInput { WorkflowName = workflow.Name })
                .WithCronSchedule(workflow.Cron)
                .Build();

        logger.Wired.Init.LogDebug
        (
            "Schedule workflow {workflow.name} - {activity.event:l}; Trigger: {workflow.trigger.key}; Cron: {workflow.trigger.cron}",
            Wired.FromScope, Wired.FromScope, cronTrigger.Key, cronTrigger.CronExpressionString
        );

        // core: Compare cron expressions only if the workflow is already scheduled.
        if (await scheduler.GetTrigger(cronTrigger.Key) is ICronTrigger { CronExpressionString: { } currentCron })
        {
            // core: Compare both cron expressions.
            if (cronTrigger is { CronExpressionString: { } otherCron } && currentCron.Equals(otherCron, StringComparison.InvariantCultureIgnoreCase))
            {
                logger.Wired.Veto.Properties(Branch.WhenNoChanges).LogInformation
                (
                    "Schedule workflow {workflow.name} - {activity.event:l}: has not changed",
                    Wired.FromScope, Wired.FromScope
                );
            }
            else
            {
                if (await scheduler.RescheduleJob(cronTrigger.Key, cronTrigger) is { } next)
                {
                    logger.Wired.Okay.Properties(Branch.WhenRescheduleJob).LogInformation
                    (
                        "Reschedule workflow {workflow.name} - {activity.event:l}; New cron: {workflow.trigger.cron}; Next execution at: {workflow.trigger.next:g}",
                        Wired.FromScope, Wired.FromScope, cronTrigger.CronExpressionString, next
                    );
                }
                else
                {
                    logger.Wired.Fail.Properties(Branch.WhenRescheduleJob).LogError
                    (
                        "Reschedule workflow {workflow.name} - {activity.event:l}: trigger {workflow.trigger.key} does not exist",
                        Wired.FromScope, Wired.FromScope, cronTrigger.Key
                    );
                }
            }
        }
        else
        {
            var next = await scheduler.ScheduleJob<TJob>(cronTrigger, job => job.DisallowConcurrentExecution());
            logger.Wired.Okay.Properties(Branch.WhenScheduleJob, ("workflow.trigger.key", cronTrigger.Key)).LogInformation
            (
                "Schedule workflow {workflow.name} - {activity.event:l}; Cron: {workflow.trigger.cron}; Next execution: {workflow.trigger.next:g}.",
                Wired.FromScope, Wired.FromScope, cronTrigger.CronExpressionString, next
            );
        }
    }

    public async Task Custom<TJob>(WorkflowPattern workflowPattern, WorkflowOverride workflowOverride) where TJob : IJob<WorkflowCustomInput>
    {
        foreach (var workflowPath in searchRepository.ForWorkflows(workflowPattern))
        {
            var trigger =
                TriggerBuilder
                    .Create<TJob>()
                    .WithIdentity(TriggerKey(WorkflowMode.Custom, workflowPath.Name))
                    .UsingInput(new WorkflowCustomInput
                    {
                        WorkflowName = workflowPath.Name,
                        WorkflowSteps = workflowOverride.Steps
                    })
                    .StartAt(workflowOverride.StartAt)
                    .WithSimpleSchedule(x => x.WithRepeatCount(0))
                    .Build();

            if (await loadWorkflow.Config(workflowPath) is { } workflow)
            {
                await Custom<TJob>(workflow, trigger);
            }
            else
            {
                logger.Wired.Fail.LogError("Schedule workflow {workflow.name} - {activity.event:l}: does not load.", workflowPath.Name, Wired.FromScope);
            }
        }
    }

    private async Task Custom<TJob>(WorkflowConfig workflow, ITrigger trigger) where TJob : IJob<WorkflowCustomInput>
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<ScheduleWorkflow>(), [ActivityStory.Baseline, ("workflow.name", workflow.Name),]);

        var scheduler = await schedulerFactory.GetScheduler();
        if (await scheduler.GetTrigger(trigger.Key) is not null)
        {
            if (await scheduler.RescheduleJob(trigger.Key, trigger) is { } next)
            {
                logger.Wired.Okay.Properties(Branch.WhenRescheduleJob).LogInformation
                (
                    "Reschedule workflow {workflow.name} - {activity.event:l}: next execution at {workflow.trigger.next:g}",
                    Wired.FromScope, Wired.FromScope, next
                );
            }
            else
            {
                logger.Wired.Fail.Properties(Branch.WhenRescheduleJob).LogError
                (
                    "Reschedule workflow {workflow.name} - {activity.event:l}: trigger {workflow.trigger.key} does not exist",
                    Wired.FromScope, Wired.FromScope, trigger.Key
                );
            }
        }
        else
        {
            var next = await scheduler.ScheduleJob<TJob>(trigger, job => job.DisallowConcurrentExecution());
            logger.Wired.Okay.Properties(Branch.WhenScheduleJob, ("workflow.trigger.key", trigger.Key)).LogInformation
            (
                "Schedule workflow {workflow.name} - {activity.event:l}; Next execution at {workflow.trigger.next:g}.",
                Wired.FromScope, Wired.FromScope, next
            );
        }
    }

    public async Task Deletion(WorkflowMode mode, string workflowName, CancellationToken cancellationToken = default)
    {
        var triggerKey = TriggerKey(mode, workflowName);

        using var scope = logger.BeginScopeAbout(Code.CallerOf<ScheduleWorkflow>(), [ActivityStory.Internal, ("workflow.trigger.key", triggerKey)]);

        try
        {
            var scheduler = await schedulerFactory.GetScheduler(cancellationToken);
            if (await scheduler.DeleteJob(JobKey.Parse(triggerKey.ToString()), cancellationToken))
            {
                logger.Wired.Okay.Properties(Branch.WhenDeleteJob).LogInformation("Delete job {job.key} - {activity.event:l}.", triggerKey, Wired.FromScope);
            }
            else
            {
                logger.Wired.Fail.Properties(Branch.WhenTriggerDoesNotExist).LogError("Delete job {job.key} - {activity.event:l}: does not exist", triggerKey, Wired.FromScope);
            }
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Delete job {job.key} - {activity.event:l}: crashed", triggerKey, Wired.FromScope);
        }
    }

    public static TriggerKey TriggerKey(WorkflowMode mode, string workflowName)
    {
        return new TriggerKey
        (
            group: $"{mode}://workflows".ToLowerInvariant(),
            name: workflowName.ToLowerInvariant()
        );
    }

    public static class Branch
    {
        public static ActivityBranch WhenNoChanges { get; } = new(nameof(WhenNoChanges));
        public static ActivityBranch WhenDeleteJob { get; } = new(nameof(WhenDeleteJob));
        public static ActivityBranch WhenRescheduleJob { get; } = new(nameof(WhenRescheduleJob));
        public static ActivityBranch WhenScheduleJob { get; } = new(nameof(WhenScheduleJob));
        public static ActivityBranch WhenTriggerDoesNotExist { get; } = new(nameof(WhenTriggerDoesNotExist));
    }
}