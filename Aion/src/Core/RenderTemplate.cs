using System;
using System.Linq;
using System.Runtime.ExceptionServices;
using Aion.Data;
using Aion.Data.Scriban;
using Microsoft.Extensions.Logging;
using Scriban;
using Scriban.Functions;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Syntax;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Core;

public class RenderTemplate(ILogger<RenderTemplate> logger)
{
    private const int MaxPassCount = 10;

    /// <summary>Renders nested expressions using a fresh evaluation context for each input template.</summary>
    public string String(string template, IRenderingModel? model = null)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<RenderTemplate>(), [ActivityStory.Internal]);
        var pass = 1;
        try
        {
            var context = new TemplateContext
            {
                StrictVariables = true,
                TryGetVariable = (context, span, variable, out value) => throw new TemplatePropertyNotFoundException(variable.Name, span),
                TryGetMember = (context, span, target, member, out value) => throw new TemplatePropertyNotFoundException(member, span)
            };

            var path = new ScriptObject();
            path.Import("with_slash", (Func<string, string>)SlashPath.Sanitize);

            context.PushGlobal(ScriptObject.From(typeof(BuiltinFunctions)));
            context.PushGlobal(ScriptObject.From(typeof(StringFunctions)));
            context.PushGlobal(new ScriptObject
            {
                ["Environment"] = new EnvironmentScriptObject(),
                ["path"] = path
            });

            // Scheduler options use environment variables before a workflow exists.
            if (model is not null)
            {
                context.PushGlobal(model.ToScriptObject());
            }

            var options = new ParserOptions { ExpressionDepthLimit = 10 };
            var current = template;
            while (true)
            {
                var parsed = Template.Parse(current, parserOptions: options);
                if (parsed.HasErrors)
                {
                    var error = parsed.Messages.First();
                    throw new TemplateSyntaxException(error.Message, error.Span);
                }

                var rendered = parsed.Render(context);

                if (rendered == current)
                {
                    logger.Wired.Okay.LogDebug("Render template - {activity.event:l}: pass {template.pass}", Wired.FromScope, pass);
                    return rendered;
                }

                if (pass == MaxPassCount)
                {
                    throw new TemplatePossiblyRecursiveException(pass);
                }

                current = rendered;
                pass++;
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
