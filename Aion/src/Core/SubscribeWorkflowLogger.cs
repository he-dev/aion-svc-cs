using System;
using System.IO;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Util.Scriban;
using Aion.Util.Serilog;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Extensions.Serilog.Core;
using Wiretap.Util;

namespace Aion.Core;

public class SubscribeWorkflowLogger
(
    ILogger<SubscribeWorkflowLogger> logger,
    LoadFile loadFile,
    CreateLogger createLogger,
    ObservableSink observableSink
)
{
    public const string ExecutionId = "workflow.execution_id";

    /// <summary>Subscribes the configured logger to events from the current workflow execution until disposed.</summary>
    /// <remarks>The enclosing workflow scope must carry <see cref="WorkflowExecutionContext.ExecutionId"/> under <see cref="ExecutionId"/>.
    /// Keep the subscription alive through the workflow's terminal event.</remarks>
    public async Task<IDisposable?> WhenConfigured(string? template, WorkflowExecutionContext context)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal, ("workflow.name", context.WorkflowName)]);

        try
        {
            if (template is null)
            {
                logger.Wired.Veto.LogDebug("Subscribe workflow logger - {activity.event:l}: no logger configured.", Wired.FromScope);
                return null;
            }

            var scriptObject = context.ToScriptObject();
            var name = RenderTemplate.String(template, scriptObject);
            if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || SlashPath.Sanitize(name).Split('/').Contains(".."))
            {
                logger.Wired.Veto.LogError("Subscribe workflow logger {logger.name} - {activity.event:l}: invalid name.", name, Wired.FromScope);
                return null;
            }

            var path = context.RepositoryHome.Join("loggers").Join($"{name}.json");
            var document = await loadFile.FromOrDefault<JsonObject>(path);
            if (document?["Serilog"] is not JsonObject jsonObject)
            {
                logger.Wired.Halt.LogError("Subscribe workflow logger {logger.path} - {activity.event:l}: does not contain Serilog property", path.Value, Wired.FromScope);
                return null;
            }

            var rendered = jsonObject.MapFilePaths(templatePath => RenderTemplate.String(templatePath, scriptObject));
            if (createLogger.FromJsonOrDefault(rendered) is not Serilog.Core.Logger workflowLogger)
            {
                logger.Wired.Halt.LogError("Subscribe workflow logger {logger.name} - {activity.event:l}: cannot create.", name, Wired.FromScope);
                return null;
            }

            // meta: We own both resources until the caller receives the subscription.
            // The inner catch releases them on failure and leaves reporting to the outer catch.
            var subscription = Disposable.Empty;
            try
            {
                // core: A single trace can span several workflow executions.
                LogEventProperty execution = (ExecutionId, context.ExecutionId);
                subscription = observableSink
                    .Where(e => e.ScalarEquals(execution))
                    .Subscribe(workflowLogger.Write);

                logger.Wired.Okay.LogInformation("Subscribe workflow logger {logger.name} - {activity.event:l}.", name, Wired.FromScope);
                return Disposable.Create(() => Unsubscribe(subscription, workflowLogger));
            }
            catch
            {
                Unsubscribe(subscription, workflowLogger);
                throw;
            }
        }
        catch (Exception ex)
        {
            logger.Wired.Fail.LogError(ex, "Subscribe workflow logger - {activity.event:l}.", Wired.FromScope);
            return null;
        }
    }

    private void Unsubscribe(IDisposable subscription, IDisposable workflowLogger)
    {
        // meta: Stop forwarding events first. Even if unsubscribing fails,
        // the logger still needs a chance to flush and close its sinks.
        try
        {
            subscription.Dispose();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to unsubscribe the supplementary workflow logger.");
        }

        try
        {
            workflowLogger.Dispose();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to dispose the supplementary workflow logger.");
        }
    }
}
