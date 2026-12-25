using System;
using System.Reactive.Disposables;
using System.Text.Json.Nodes;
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
    CreateLogger createLogger,
    ObservableSink observableSink
)
{
    /// <summary>Subscribes the configured logger to events from the current trace until disposed.</summary>
    /// <remarks>Keep the subscription alive through the workflow's terminal event.</remarks>
    public IDisposable? WhenConfigured(JsonNode? configuration)
    {
        if (configuration is not null and not JsonObject)
        {
            throw new ArgumentException("Expected a resolved Serilog configuration.", nameof(configuration));
        }

        using var scope = logger.BeginScopeAbout(Code<SubscribeWorkflowLogger>.WithCaller().Kebab, ActivityStory.Internal);
        if (configuration is null)
        {
            logger.Wired.Veto.LogDebug("Subscribe workflow logger - {activity.event:l}: no logger configured.", Wired.FromScope);
            return null;
        }

        try
        {
            if (createLogger.FromJsonOrDefault(configuration.AsObject()) is not Serilog.Core.Logger workflowLogger)
            {
                logger.Wired.Halt.LogError("Subscribe workflow logger - {activity.event:l}: cannot create.", Wired.FromScope);
                return null;
            }

            // meta: We own both resources until the caller receives the subscription.
            // The inner catch releases them on failure and leaves reporting to the outer catch.
            var subscription = Disposable.Empty;
            try
            {
                subscription =
                    observableSink
                        .ForCurrentTrace()
                        .Subscribe(workflowLogger.Write);

                logger.Wired.Okay.LogInformation("Subscribe workflow logger - {activity.event:l}.", Wired.FromScope);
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