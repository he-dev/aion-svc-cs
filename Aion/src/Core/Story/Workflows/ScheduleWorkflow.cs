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
                    .WithIdentity(group: "default://workflows", name: "polling")
                    .WithCronSchedule(schedulerOptions.Value.Polling.Cron)
                    .StartAt(DateTimeOffset.UtcNow + schedulerOptions.Value.StartDelay)
                    .Build();

            var next = await scheduler.ScheduleJob<TJob>(trigger);

            logger.With.Last.LogInformation("Schedule workflow polling - {@activity.toast:l}: next execution at {workflow.polling.next:g}", ActivityToast.Okay, next);
        }
        catch (Exception ex)
        {
            logger.With.Last.LogError(ex, "Schedule workflow polling - {@activity.toast:l}: crashed", ActivityToast.Fail);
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
        foreach (var workflowPath in findWorkflows.Where(workflowPattern))
        {
            if (await loadWorkflow.Config(workflowPath) is { } workflow)
            {
                await Default<TJob>(workflow);
            }
            else
            {
                logger.LogError("Schedule workflow {workflow.name} - {@activity.toast:l}: does not load", workflowPath.Name, ActivityToast.Fail);
            }
        }
    }

    private async Task Default<TJob>(WorkflowConfig workflow) where TJob : IJob<WorkflowDefaultInput>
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

        logger.With.First.LogDebug
        (
            "Schedule workflow {workflow.name} - {@activity.toast:l}; Trigger: {workflow.trigger.key}; Cron: {workflow.trigger.cron}",
            workflow.Name, ActivityToast.Info, cronTrigger.Key, cronTrigger.CronExpressionString
        );

        // core: Compare cron expressions only if the workflow is already scheduled.
        if (await scheduler.GetTrigger(cronTrigger.Key) is ICronTrigger { CronExpressionString: { } currentCron })
        {
            // core: Compare both cron expressions.
            if (cronTrigger is { CronExpressionString: { } otherCron } && currentCron.Equals(otherCron, StringComparison.InvariantCultureIgnoreCase))
            {
                logger.With.Last.Properties(Branch.WhenNoChanges).LogInformation
                (
                    "Schedule workflow {workflow.name} - {@activity.toast:l}: has not changed",
                    workflow.Name, ActivityToast.Veto
                );
            }
            else
            {
                if (await scheduler.RescheduleJob(cronTrigger.Key, cronTrigger) is { } next)
                {
                    logger.With.Last.Properties(Branch.WhenRescheduleJob).LogInformation
                    (
                        "Reschedule workflow {workflow.name} - {@activity.toast:l}; New cron: {workflow.trigger.cron}; Next execution at: {workflow.trigger.next:g}",
                        workflow.Name, ActivityToast.Okay, cronTrigger.CronExpressionString, next
                    );
                }
                else
                {
                    logger.With.Last.Properties(Branch.WhenRescheduleJob).LogError
                    (
                        "Reschedule workflow {workflow.name} - {@activity.toast:l}: trigger {workflow.trigger.key} does not exist",
                        workflow.Name, ActivityToast.Fail, cronTrigger.Key
                    );
                }
            }
        }
        else
        {
            var next = await scheduler.ScheduleJob<TJob>(cronTrigger, job => job.DisallowConcurrentExecution());
            logger.With.Last.Properties(Branch.WhenScheduleJob, ("workflow.trigger.key", cronTrigger.Key)).LogInformation
            (
                "Schedule workflow {workflow.name} - {@activity.toast:l}; Cron: {workflow.trigger.cron}; Next execution: {workflow.trigger.next:g}.",
                workflow.Name, ActivityToast.Okay, cronTrigger.CronExpressionString, next
            );
        }
    }

    public async Task Custom<TJob>(WorkflowPattern workflowPattern, WorkflowOverride workflowOverride) where TJob : IJob<WorkflowCustomInput>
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
                await Custom<TJob>(workflow, trigger);
            }
            else
            {
                logger.LogError("Schedule workflow {workflow.name} - {@activity.toast:l}: does not load.", workflowPath.Name, ActivityToast.Fail);
            }
        }
    }

    private async Task Custom<TJob>(WorkflowConfig workflow, ITrigger trigger) where TJob : IJob<WorkflowCustomInput>
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Baseline, ("workflow.name", workflow.Name),]);

        var scheduler = await schedulerFactory.GetScheduler();
        if (await scheduler.GetTrigger(trigger.Key) is not null)
        {
            if (await scheduler.RescheduleJob(trigger.Key, trigger) is { } next)
            {
                logger.With.Last.Properties(Branch.WhenRescheduleJob).LogInformation
                (
                    "Reschedule workflow {workflow.name} - {@activity.toast:l}: new cron {workflow.trigger.cron}; Next execution at {workflow.trigger.next:g}",
                    workflow.Name, ActivityToast.Okay, next
                );
            }
            else
            {
                logger.With.Last.Properties(Branch.WhenRescheduleJob).LogError
                (
                    "Reschedule workflow {workflow.name} - {@activity.toast:l}: trigger {workflow.trigger.key} does not exist",
                    workflow.Name, ActivityToast.Fail, trigger.Key
                );
            }
        }
        else
        {
            var next = await scheduler.ScheduleJob<TJob>(trigger, job => job.DisallowConcurrentExecution());
            logger.With.Last.Properties(Branch.WhenScheduleJob, ("workflow.trigger.key", trigger.Key)).LogInformation
            (
                "Schedule workflow {workflow.name} - {@activity.toast:l}; Next execution at {workflow.trigger.next:g}.",
                workflow.Name, ActivityToast.Okay, next
            );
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
                logger.With.Last.Properties(Branch.WhenDeleteJob).LogInformation("Delete job {job.key} - {@activity.toast:l}.", triggerKey, ActivityToast.Okay);
            }
            else
            {
                logger.With.Last.Properties(Branch.WhenTriggerDoesNotExist).LogError("Delete job {job.key} - {@activity.toast:l}: does not exist", triggerKey, ActivityToast.Fail);
            }
        }
        catch (Exception e)
        {
            logger.With.Last.LogError(e, "Delete job {job.key} - {@activity.toast:l}: crashed", triggerKey, ActivityToast.Fail);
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