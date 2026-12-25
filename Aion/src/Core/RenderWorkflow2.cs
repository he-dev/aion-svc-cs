using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Aion.Data;
using Aion.Data.Configs;
using Aion.Data.Scheduler;
using Aion.Data.Scriban;
using Aion.Util.Serilog;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scriban;
using Scriban.Functions;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Syntax;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class RenderWorkflow2
(
    ILogger<RenderWorkflow2> logger,
    IOptions<SchedulerOptions> schedulerOptions,
    RenderTemplate2 renderTemplate,
    LoadFile loadFile
)
{
    /// <summary>Renders workflow variables and resolves the optional logger for the current execution.</summary>
    public async Task<WorkflowConfig> Config(WorkflowConfig workflow)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal, ("workflow.name", workflow.Name)]);
        try
        {
            // Variables see only constants so their declaration order never affects the result.
            var model = Model(workflow);
            var variables = workflow.Variables.ToImmutableDictionary
            (
                variable => variable.Key,
                variable => variable.Value.TryGetValue<string>(out var template)
                    ? JsonValue.Create(renderTemplate.String(template, model))!
                    : variable.Value,
                workflow.Variables.KeyComparer
            );

            model = model with { WorkflowVariables = variables };
            var configuration = workflow.Logger is null ? null : await Logger(workflow.Logger.GetValue<string>(), model);

            logger.Wired.Okay.LogDebug("Render workflow {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope);
            return workflow with { Variables = variables, Logger = configuration };
        }
        catch (RenderTemplateException)
        {
            logger.Wired.Halt.LogError("Render workflow {workflow.name} - {activity.event:l}: variable rendering failed", Wired.FromScope, Wired.FromScope);
            throw;
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Render workflow {workflow.name} - {activity.event:l}", Wired.FromScope, Wired.FromScope);
            throw;
        }
    }

    /// <summary>Renders a step inside its execution activity using the previously rendered workflow variables.</summary>
    public StepConfig Step(WorkflowConfig workflow, StepConfig step)
    {
        // The external process must correlate with the step's span.
        var model = Model(workflow) with
        {
            WorkflowVariables = workflow.Variables,
            StepIndex = step.Index,
            StepName = step.Name,
            SpanId = Activity.Current!.SpanId
        };

        return step with
        {
            FileName = renderTemplate.String(step.FileName, model),
            Arguments = [.. step.Arguments.Select(argument => renderTemplate.String(argument, model).Trim())],
            Environment = step.Environment.ToImmutableDictionary
            (
                variable => variable.Key,
                variable => renderTemplate.String(variable.Value, model),
                step.Environment.KeyComparer
            )
        };
    }

    private async Task<JsonObject?> Logger(string reference, WorkflowRenderingModel2 model)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal]);
        try
        {
            var name = renderTemplate.String(reference, model);
            if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || SlashPath.Sanitize(name).Split('/').Contains(".."))
            {
                logger.Wired.Veto.LogError("Render workflow logger {logger.name} - {activity.event:l}: invalid name", name, Wired.FromScope);
                return null;
            }

            SlashPath path = Path.Join(schedulerOptions.Value.Repository.Path, "loggers", $"{name}.json");
            if (await loadFile.FromOrDefault<JsonObject>(path) is not { } document)
            {
                logger.Wired.Halt.LogError("Render workflow logger {logger.path} - {activity.event:l}: could not load file", path.Value, Wired.FromScope);
                return null;
            }

            if (document["Serilog"] is not JsonObject serilog)
            {
                logger.Wired.Halt.LogError("Render workflow logger {logger.path} - {activity.event:l}: missing Serilog object", path.Value, Wired.FromScope);
                return null;
            }

            var configuration = serilog.MapFilePaths(template => renderTemplate.String(template, model));
            logger.Wired.Okay.LogDebug("Render workflow logger {logger.name} - {activity.event:l}", name, Wired.FromScope);
            return configuration;
        }
        catch (RenderTemplateException)
        {
            logger.Wired.Halt.LogError("Render workflow logger - {activity.event:l}: template rendering failed", Wired.FromScope);
            return null;
        }
        catch (Exception e)
        {
            // A broken supplementary logger must leave the workflow executable.
            logger.Wired.Fail.LogError(e, "Render workflow logger - {activity.event:l}", Wired.FromScope);
            return null;
        }
    }

    private WorkflowRenderingModel2 Model(WorkflowConfig workflow)
    {
        var repository = schedulerOptions.Value.Repository;
        return new WorkflowRenderingModel2
        {
            RepositoryPath = repository.Path,
            RepositoryName = repository.Name,
            WorkflowName = workflow.Name,
            WorkflowMode = workflow.Mode,
            TraceId = Activity.Current!.TraceId
        };
    }
}

public class RenderTemplate2(ILogger<RenderTemplate2> logger)
{
    private const int MaxPassCount = 10;

    /// <summary>Renders nested expressions using a fresh evaluation context for each input template.</summary>
    public string String(string template, IRenderingModel model)
    {
        using var scope = logger.BeginScopeAboutCaller([ActivityStory.Internal]);
        var pass = 1;
        try
        {
            var context = new TemplateContext
            {
                StrictVariables = true,
                TryGetVariable = (context, span, variable, out value) => throw new TemplatePropertyNotFoundException(variable.Name, span),
                TryGetMember = (context, span, target, member, out value) => throw new TemplatePropertyNotFoundException(member, span)
            };

            context.PushGlobal(ScriptObject.From(typeof(BuiltinFunctions)));
            context.PushGlobal(ScriptObject.From(typeof(StringFunctions)));
            context.PushGlobal(new ScriptObject { ["Environment"] = new EnvironmentScriptObject() });
            context.PushGlobal(model.ToScriptObject());

            var options = new ParserOptions { ExpressionDepthLimit = 10 };
            var current = template;
            while (true)
            {
                var parsed = Template.Parse(current, parserOptions: options);
                //if (Template.Parse(current, parserOptions: options) is { HasErrors: true } parsed)
                if (parsed.HasErrors)
                {
                    var error = parsed.Messages.First();
                    throw new TemplateSyntaxException(error.Message, error.Span);
                }

                var rendered = parsed.Render(context);

                // An unchanged expression can be a self-reference. Only plain output is complete.
                if (!rendered.Contains("{{", StringComparison.Ordinal))
                {
                    logger.Wired.Okay.LogDebug("Render template - {activity.event:l}: pass {template.pass}", Wired.FromScope, pass);
                    return rendered;
                }

                if (++pass == MaxPassCount)
                {
                    throw new TemplatePossiblyRecursiveException(pass);
                }

                current = rendered;
            }
        }
        // meta: Scriban wraps exceptions from both lookup callbacks. Preserve the original failure and its source span.
        catch (Exception failure) when (failure.GetBaseException() is TemplatePropertyNotFoundException e)
        {
            logger.Wired.Fail.LogError
            (
                "Render template - {activity.event:l}: unknown property {template.property} at {template.line}:{template.column} on pass {template.pass}",
                Wired.FromScope, e.PropertyName, e.Span.Start.Line + 1, e.Span.Start.Column + 1, pass
            );
            ExceptionDispatchInfo.Throw(e);
            throw;
        }
        catch (TemplateSyntaxException e)
        {
            logger.Wired.Fail.LogError
            (
                "Render template - {activity.event:l}: syntax error at {template.line}:{template.column} on pass {template.pass}: {template.error}",
                Wired.FromScope, e.Span.Start.Line + 1, e.Span.Start.Column + 1, pass, e.Message
            );
            throw;
        }
        catch (TemplatePossiblyRecursiveException)
        {
            logger.Wired.Fail.LogError("Render template - {activity.event:l}: possible recursive reference after {template.pass} passes", Wired.FromScope, pass);
            throw;
        }
        catch (ScriptRuntimeException e)
        {
            logger.Wired.Fail.LogError
            (
                "Render template - {activity.event:l}: evaluation failed at {template.line}:{template.column} on pass {template.pass}: {template.error}",
                Wired.FromScope, e.Span.Start.Line + 1, e.Span.Start.Column + 1, pass, e.OriginalMessage
            );
            throw new RenderTemplateException(e.OriginalMessage, e);
        }
        catch (Exception e)
        {
            logger.Wired.Fail.LogError(e, "Render template - {activity.event:l}: unexpected error on pass {template.pass}", Wired.FromScope, pass);
            throw new RenderTemplateException("Template evaluation failed.", e);
        }
    }
}

public class RenderTemplateException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class TemplatePropertyNotFoundException(string propertyName, SourceSpan span)
    : RenderTemplateException($"Unknown template property '{propertyName}'.")
{
    public string PropertyName { get; } = propertyName;
    public SourceSpan Span { get; } = span;
}

public sealed class TemplateSyntaxException(string message, SourceSpan span) : RenderTemplateException(message)
{
    public SourceSpan Span { get; } = span;
}

public sealed class TemplatePossiblyRecursiveException(int passes)
    : RenderTemplateException($"Possible recursive reference after {passes} rendering passes.");