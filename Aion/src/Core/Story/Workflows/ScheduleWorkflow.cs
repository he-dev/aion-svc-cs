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

            logger.Baseline.LogInformation("Workflow polling starts. Next run at '{workflow.polling.next}'.", next);
        }
        catch (Exception ex)
        {
            logger.Baseline.LogError(ex, "Workflow polling crashes.");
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
                logger.Baseline.LogError("Skips workflow {workflow.name} because it does not load.", workflowPath.Name);
            }
        }
    }

    private async Task AsCron<TJob>(WorkflowConfig workflow) where TJob : IJob<WorkflowDefaultInput>
    {
        using var about = logger.Baseline.BeginScopeAboutCaller
        ([
            ("workflow.name", workflow.Name)
        ]);

        var scheduler = await schedulerFactory.GetScheduler();
        var cronTrigger =
            (ICronTrigger)TriggerBuilder
                .Create<TJob>()
                .WithIdentity(TriggerKey(WorkflowMode.Default, workflow.Name))
                .UsingInput(new WorkflowDefaultInput { WorkflowName = workflow.Name })
                .WithCronSchedule(workflow.Cron)
                .Build();

        about.First.LogDebug("Scheduling trigger {workflow.trigger.key} as {workflow.trigger.cron}", cronTrigger.Key, cronTrigger.CronExpressionString);

        // core: Compare cron expressions only if the workflow is already scheduled.
        if (await scheduler.GetTrigger(cronTrigger.Key) is ICronTrigger { CronExpressionString: { } currentCron })
        {
            // core: Compare both cron expressions.
            if (cronTrigger is { CronExpressionString: { } otherCron } && currentCron.Equals(otherCron, StringComparison.InvariantCultureIgnoreCase))
            {
                about.Last.With(Branch.WhenNoChanges).LogInformation
                (
                    "Workflow schedule for {workflow.name} has not changed: {workflow.trigger.cron}.",
                    workflow.Name, cronTrigger.CronExpressionString
                );
            }
            else
            {
                if (await scheduler.RescheduleJob(cronTrigger.Key, cronTrigger) is { } next)
                {
                    about.Last.With(Branch.WhenRescheduleJob).LogInformation
                    (
                        "Reschedules workflow {workflow.name} to {workflow.trigger.cron}. Next execution at {workflow.trigger.next}.",
                        workflow.Name, cronTrigger.CronExpressionString, next
                    );
                }
                else
                {
                    about.Last.With(Branch.WhenRescheduleJob).LogError("Trigger {workflow.trigger.key} does not exist.", cronTrigger.Key);
                }
            }
        }
        else
        {
            var next = await scheduler.ScheduleJob<TJob>(cronTrigger, job => job.DisallowConcurrentExecution());
            about.Last.With(Branch.WhenScheduleJob).LogInformation
            (
                "Schedules {workflow.trigger.key} to {workflow.trigger.cron}. Next execution at {workflow.trigger.next}.",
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
                logger.Baseline.LogError("Skips workflow '{workflow.name}' because it does not load.", workflowPath.Name);
            }
        }
    }

    private async Task AsOnce<TJob>(WorkflowConfig workflow, ITrigger trigger) where TJob : IJob<WorkflowCustomInput>
    {
        using var about = logger.Baseline.BeginScopeAboutCaller
        ([
            ("workflow.name", workflow.Name),
        ]);
        about.First.Internal.LogDebug(null);

        var scheduler = await schedulerFactory.GetScheduler();
        if (await scheduler.GetTrigger(trigger.Key) is not null)
        {
            if (await scheduler.RescheduleJob(trigger.Key, trigger) is { } next)
            {
                about.Last.With(Branch.WhenRescheduleJob).LogInformation("Reschedules {workflow.name}. Next execution at {workflow.trigger.next}.", workflow.Name, next);
            }
            else
            {
                about.Last.With(Branch.WhenTriggerDoesNotExist).LogError("Cannot reschedule {workflow.name}.");
            }
        }
        else
        {
            var next = await scheduler.ScheduleJob<TJob>(trigger, job => job.DisallowConcurrentExecution());
            about.Last.With(Branch.WhenScheduleJob).LogInformation("Schedules workflows {workflow.name}. Next execution at {workflow.trigger.next}.", workflow.Name, next);
        }
    }

    public async Task Deletion(WorkflowMode mode, string workflowName, CancellationToken cancellationToken = default)
    {
        var triggerKey = TriggerKey(mode, workflowName);

        using var scope = logger.Internal.BeginScopeAbout<ScheduleWorkflow>
        ([
            ("workflow.trigger.key", triggerKey)
        ]);
        scope.First.LogDebug(null);

        try
        {
            var scheduler = await schedulerFactory.GetScheduler(cancellationToken);
            if (await scheduler.DeleteJob(JobKey.Parse(triggerKey.ToString()), cancellationToken))
            {
                scope.Last.With(Branch.WhenDeleteJob).LogInformation("Deletes job {job.key}.", triggerKey);
            }
            else
            {
                scope.Last.With(Branch.WhenTriggerDoesNotExist).LogInformation("Job {job.key} does not exist.");
            }
        }
        catch (Exception e)
        {
            scope.Last.LogError(e, "Fails to delete trigger {job.key}.");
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