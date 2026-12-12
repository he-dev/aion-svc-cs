using System;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.JobInputs;
using Aion.Data.Scheduler;
using Aion.Util;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core.Story.Workflows;

public class ScheduleWorkflow
(
    ILogger<ScheduleWorkflow> logger,
    IOptions<SchedulerOptions> schedulerOptions,
    ISchedulerFactory schedulerFactory,
    FindWorkflows findWorkflows,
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
                    .WithIdentity(group: "job://polling", name: schedulerOptions.Value.Repository.Name)
                    .WithCronSchedule(schedulerOptions.Value.Polling.Cron)
                    .StartAt(DateTimeOffset.UtcNow + schedulerOptions.Value.StartDelay)
                    .Build();

            var next = await scheduler.ScheduleJob<TJob>(trigger);

            logger.With.Last.LogInformation("Schedule workflow polling - okay: next run at {workflow.polling.next}.", next);
        }
        catch (Exception ex)
        {
            logger.With.Last.LogError(ex, "Schedule workflow polling - fail: crash.");
            throw new JobExecutionException(ex);
        }
    }

    /// <summary>
    ///
    /// </summary>
    /// <remarks>Logs <c>activity.branch</c>.</remarks>
    /// <param name="workflowPattern"></param>
    /// <typeparam name="TJob"></typeparam>
    public async Task AsCron<TJob>(WorkflowPattern workflowPattern) where TJob : IJob<WorkflowDefaultInput>
    {
        foreach (var workflowPath in findWorkflows.Where(workflowPattern))
        {
            if (await loadWorkflow.Config(workflowPath) is { } workflow)
            {
                await AsCron<TJob>(workflow);
            }
            else
            {
                logger.LogError("Skips workflow {workflow.name} because it does not load.", workflowPath.Name);
            }
        }
    }

    private async Task AsCron<TJob>(WorkflowConfig workflow) where TJob : IJob<WorkflowDefaultInput>
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Baseline, ("workflow.name", workflow.Name)]);

        var scheduler = await schedulerFactory.GetScheduler();
        var cronTrigger =
            (ICronTrigger)TriggerBuilder
                .Create<TJob>()
                .WithIdentity(TriggerKey(WorkflowMode.Default, workflow.Name))
                .UsingInput(new WorkflowDefaultInput { WorkflowName = workflow.Name })
                .WithCronSchedule(workflow.Cron)
                .Build();

        logger.With.First.LogDebug("Scheduling trigger {workflow.trigger.key} as {workflow.trigger.cron}", cronTrigger.Key, cronTrigger.CronExpressionString);

        // core: Compare cron expressions only if the workflow is already scheduled.
        if (await scheduler.GetTrigger(cronTrigger.Key) is ICronTrigger { CronExpressionString: { } currentCron })
        {
            // core: Compare both cron expressions.
            if (cronTrigger is { CronExpressionString: { } otherCron } && currentCron.Equals(otherCron, StringComparison.InvariantCultureIgnoreCase))
            {
                logger.With.Last.Properties(Branch.WhenNoChanges).LogInformation
                (
                    "Workflow schedule for {workflow.name} has not changed: {workflow.trigger.cron}.",
                    workflow.Name, cronTrigger.CronExpressionString
                );
            }
            else
            {
                if (await scheduler.RescheduleJob(cronTrigger.Key, cronTrigger) is { } next)
                {
                    logger.With.Last.Properties(Branch.WhenRescheduleJob).LogInformation
                    (
                        "Reschedules workflow {workflow.name} to {workflow.trigger.cron}. Next execution at {workflow.trigger.next}.",
                        workflow.Name, cronTrigger.CronExpressionString, next
                    );
                }
                else
                {
                    logger.With.Last.Properties(Branch.WhenRescheduleJob).LogError("Trigger {workflow.trigger.key} does not exist.", cronTrigger.Key);
                }
            }
        }
        else
        {
            var next = await scheduler.ScheduleJob<TJob>(cronTrigger, job => job.DisallowConcurrentExecution());
            logger.With.Last.Properties(Branch.WhenScheduleJob).LogInformation
            (
                "Scheduling {workflow.trigger.key} to {workflow.trigger.cron} - okay. Next execution at {workflow.trigger.next}.",
                cronTrigger.Key, cronTrigger.CronExpressionString, next
            );
        }
    }

    public async Task AsOnce<TJob>(WorkflowPattern workflowPattern, WorkflowOverride workflowOverride) where TJob : IJob<WorkflowCustomInput>
    {
        foreach (var workflowPath in findWorkflows.Where(workflowPattern))
        {
            var trigger =
                TriggerBuilder
                    .Create<TJob>()
                    .WithIdentity(TriggerKey(WorkflowMode.Custom, workflowPath))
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
                await AsOnce<TJob>(workflow, trigger);
            }
            else
            {
                logger.LogError("Skips workflow {workflow.name} because it does not load.", workflowPath.Name);
            }
        }
    }

    private async Task AsOnce<TJob>(WorkflowConfig workflow, ITrigger trigger) where TJob : IJob<WorkflowCustomInput>
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Baseline, ("workflow.name", workflow.Name),]);

        var scheduler = await schedulerFactory.GetScheduler();
        if (await scheduler.GetTrigger(trigger.Key) is not null)
        {
            if (await scheduler.RescheduleJob(trigger.Key, trigger) is { } next)
            {
                logger.With.Last.Properties(Branch.WhenRescheduleJob).LogInformation("Reschedules {workflow.name}. Next execution at {workflow.trigger.next}.", workflow.Name, next);
            }
            else
            {
                logger.With.Last.Properties(Branch.WhenTriggerDoesNotExist).LogError("Cannot reschedule {workflow.name}.");
            }
        }
        else
        {
            var next = await scheduler.ScheduleJob<TJob>(trigger, job => job.DisallowConcurrentExecution());
            logger.With.Last.Properties(Branch.WhenScheduleJob).LogInformation("Schedules workflows {workflow.name}. Next execution at {workflow.trigger.next}.", workflow.Name, next);
        }
    }

    public async Task Deletion(WorkflowMode mode, string workflowName, CancellationToken cancellationToken = default)
    {
        var triggerKey = TriggerKey(mode, workflowName);

        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal, ("workflow.trigger.key", triggerKey)]);

        try
        {
            var scheduler = await schedulerFactory.GetScheduler(cancellationToken);
            if (await scheduler.DeleteJob(JobKey.Parse(triggerKey.ToString()), cancellationToken))
            {
                logger.With.Last.Properties(Branch.WhenDeleteJob).LogInformation("Deletes job {job.key}.", triggerKey);
            }
            else
            {
                logger.With.Last.Properties(Branch.WhenTriggerDoesNotExist).LogInformation("Job {job.key} does not exist.");
            }
        }
        catch (Exception e)
        {
            logger.With.Last.LogError(e, "Fails to delete trigger {job.key}.");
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