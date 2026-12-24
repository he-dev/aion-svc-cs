using System.Collections;
using System.Collections.Generic;
using Aion.Data;
using Aion.Util.Scriban;
using Scriban.Runtime;

namespace Aion.Core;

public sealed class RenderStepProperty(RenderWorkflowProperty renderWorkflowProperty) : IEnumerable<TemplateVariable>
{
    public required int StepIndex { get; init; }
    public required string? StepName { get; init; }
    public required string SpanId { get; init; }

    private IScriptObject ScriptObject => field ??= this.ToScriptObject();

    public string FromTemplate(string template)
    {
        return RenderTemplate.String(template, ScriptObject);
    }

    public IEnumerator<TemplateVariable> GetEnumerator()
    {
        foreach (var variable in renderWorkflowProperty)
        {
            yield return variable;
        }

        yield return TemplateVariable.Trace("SpanId", SpanId);
        yield return TemplateVariable.Step("Index", StepIndex);
        yield return TemplateVariable.Step("Name", StepName);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
