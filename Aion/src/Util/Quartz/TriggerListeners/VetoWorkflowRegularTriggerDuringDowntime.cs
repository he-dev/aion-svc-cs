using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aion.Core;
using Aion.Data;
using Aion.Data.JobInputs;
using Microsoft.Extensions.Logging;
using Quartz;
using Wiretap.Core;

namespace Aion.Util.Quartz.TriggerListeners;

public class VetoWorkflowRegularTriggerDuringDowntime
(
    ILogger<VetoWorkflowRegularTriggerDuringDowntime> logger,
    SearchRepository searchRepository
) : ITriggerListener
{
    public string Name => nameof(VetoWorkflowRegularTriggerDuringDowntime);

    public async ValueTask<bool> VetoJobExecution(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var input = context.GetInput<WorkflowDefaultInput>() ?? throw new InvalidOperationException($"Trigger {trigger.Key} is missing its input.");
        using var scope = logger.BeginScopeWith(("workflow.name", input.WorkflowName));

        try
        {
            // core: Get the triggered workflow's path and check its downtime.
            var workflowMatch = searchRepository.ForWorkflows(WorkflowPattern.Parse(input.WorkflowName)).Single();
            if (await WorkflowDowntime.FromFile(workflowMatch) is { } workflowDowntime)
            {
                if (workflowDowntime.Status == WorkflowDowntimeStatus.Expired)
                {
                    logger.LogWarning("Workflow downtime has expired on {downtime.expires_at} and will be deleted.", workflowDowntime.EndsOnUtc.ToLocalTime());
                    await workflowDowntime.EndsNow();
                }

                logger.LogDebug("Workflow {workflow.name} is currently {Status}.", input.WorkflowName, workflowDowntime.Status);
                return workflowDowntime.Status == WorkflowDowntimeStatus.Ongoing;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Workflow downtime could not be checked.");

            try
            {
                if (ex is WorkflowDowntimeIssue issue)
                {
                    File.Delete(issue.Path);
                }
            }
            catch (Exception inner)
            {
                logger.LogError(inner, "Workflow downtime could not be cleaned up.");
            }

            // core: Use the fail-close principle. If not sure whether it's open, then it's closed.
            return true;
        }

        logger.LogDebug("Workflow {@workflow.name} does not have an ongoing downtime.", input.WorkflowName);
        return false;
    }

    public ValueTask TriggerFired(ITrigger trigger, IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var workflowPath = trigger.JobDataMap.GetString("WorkflowPath")!;

        using var scope = logger.BeginScopeWith(("@workflow.name", workflowPath));
        logger.LogDebug("Workflow trigger '{trigger.name}' has fired.", trigger.Key.Name);
        return ValueTask.CompletedTask;
    }

    public ValueTask TriggerMisfired(ITrigger trigger, CancellationToken cancellationToken = default)
    {
        var workflowPath = trigger.JobDataMap.GetString("WorkflowPath")!;

        using var scope = logger.BeginScopeWith(("@workflow.name", workflowPath));
        logger.LogWarning("Workflow trigger '{trigger.name}' has misfired.", trigger.Key.Name);
        return ValueTask.CompletedTask;
    }

    public ValueTask TriggerComplete(ITrigger trigger, IJobExecutionContext context, SchedulerInstruction triggerInstructionCode, CancellationToken cancellationToken = default)
    {
        return ValueTask.CompletedTask;
    }
}