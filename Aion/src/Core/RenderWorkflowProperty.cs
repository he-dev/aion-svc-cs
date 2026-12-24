using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Aion.Data;
using Aion.Util.Scriban;
using Scriban.Runtime;

namespace Aion.Core;

public sealed class RenderWorkflowProperty(IReadOnlyDictionary<string, string> variables) : IEnumerable<TemplateVariable>
{
    /// <summary>Identifies the Quartz firing across the workflow and its external processes.</summary>
    public required string TraceId { get; init; }

    public required SlashPath RepositoryHome { get; init; }
    public required string RepositoryName { get; init; }
    public required string WorkflowName { get; init; }
    public required WorkflowMode WorkflowMode { get; init; }

    public IReadOnlyDictionary<string, string> WorkflowVariables
    {
        get
        {
            if (field is not null)
            {
                return field;
            }

            // note: Using only constants keeps rendering independent of declaration order.
            var scriptObject = Constant().ToScriptObject();
            return field = variables.ToDictionary
            (
                variable => variable.Key,
                variable => RenderTemplate.String(variable.Value, scriptObject)
            );
        }
    }

    private IScriptObject ScriptObject => field ??= this.ToScriptObject();

    public string FromTemplate(string template)
    {
        return RenderTemplate.String(template, ScriptObject);
    }

    private IEnumerable<TemplateVariable> Constant()
    {
        yield return TemplateVariable.Repository("Path", RepositoryHome.Value);
        yield return TemplateVariable.Repository("Name", RepositoryName);
        yield return TemplateVariable.Workflow("Name", WorkflowName);
        yield return TemplateVariable.Workflow("Mode", WorkflowMode);
        yield return TemplateVariable.Trace("Id", TraceId);
    }

    public IEnumerator<TemplateVariable> GetEnumerator()
    {
        foreach (var variable in Constant())
        {
            yield return variable;
        }

        foreach (var (name, value) in WorkflowVariables)
        {
            yield return TemplateVariable.Workflow(name, value);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
