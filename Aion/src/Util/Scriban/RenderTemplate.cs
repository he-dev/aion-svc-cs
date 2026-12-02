using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Aion.Data.Templating;
using Scriban;
using Scriban.Functions;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Syntax;

namespace Aion.Util.Scriban;

public record TemplateVariable(string Group, string Name, object? Value)
{
    public static TemplateVariable Repository(string name, object? value) => new(nameof(Repository), name, value);
    public static TemplateVariable Workflow(string name, object? value) => new(nameof(Workflow), name, value);
    public static TemplateVariable Step(string name, object? value) => new(nameof(Step), name, value);
    public static TemplateVariable Trace(string name, object? value) => new(nameof(Trace), name, value);
}

public static class Extensions
{
    public static IScriptObject ToScriptObject(this IEnumerable<TemplateVariable> variables)
    {
        var groups = new ScriptObject(StringComparer.InvariantCultureIgnoreCase);
        foreach (var group in variables.GroupBy(x => x.Group))
        {
            var scriptObject = new ScriptObject(StringComparer.InvariantCultureIgnoreCase);
            scriptObject.Import(group.ToDictionary(t => t.Name, t => t.Value));

            groups.Import(new ScriptObject(StringComparer.InvariantCultureIgnoreCase)
            {
                [group.Key] = scriptObject
            });
        }

        return groups;
    }
}

// https://github.com/scriban/scriban/tree/master/doc

// util: Makes creating variable groups more convenient.
public static class RenderTemplate
{
    private const int MaxPassCount = 10;

    [return: NotNullIfNotNull("template")]
    public static string? Render(this string? template, IScriptObject? scriptObject = null)
    {
        return String(template, scriptObject);
    }

    [return: NotNullIfNotNull("template")]
    public static string? String(string? template, IScriptObject? scriptObject = null)
    {
        if (template is null)
        {
            return null;
        }

        // note: Scriban's documentation recommends creating everything from scratch each time.
        var context = new TemplateContext
        {
            // core: Make sure no missing variable goes unnoticed.
            StrictVariables = true,
            // ReSharper disable once ConvertToLambdaExpression
            // hack: Scriban does not always throw exceptions when variables are missing despite the above flag. This way it does.
            TryGetMember = (context, span, target, member, out value) =>
            {
                // hack: This is a fake comment, so that ReSharper does not put everything in a single line.
                throw new ScriptRuntimeException(span, $"Variable '{member}' not found while rendering '{context.CurrentGlobal}'.");
            }
        };

        context.PushGlobal(ScriptObject.From(typeof(BuiltinFunctions)));
        context.PushGlobal(ScriptObject.From(typeof(StringFunctions)));
        context.PushGlobal(new ScriptObject { ["Environment"] = new EnvironmentScriptObject() });
        if(scriptObject is not null)
        {
            context.PushGlobal(scriptObject);
        }

        var current = template;
        var previous = string.Empty;
        var passCount = 0;

        var parserOptions = new ParserOptions
        {
            ExpressionDepthLimit = 10
        };

        // core: Ensure we also render nested variables but don't fall into an infinite loop.
        while (current != previous && passCount < MaxPassCount)
        {
            previous = current;
            try
            {
                current = Template.Parse(current, parserOptions: parserOptions).Render(context);
            }
            catch (Exception ex)
            {
                throw new RenderTemplateStringException(template, ex);
            }

            // core: Apparently it's still not fully rendered.
            if (++passCount > MaxPassCount)
            {
                throw new Exception($"Template '{template}' does not stabilize after {MaxPassCount} passes at '{current}'.");
            }
        }

        return current;
    }
}

public class RenderTemplateStringException(string template, Exception inner)
    : Exception($"Cannot render '{template}'.", inner);