using System;
using Aion.Core;
using Scriban;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Syntax;

namespace Aion.Data.Scriban;

public class EnvironmentScriptObject : ScriptObject
{
    // meta: Scriban calls this for BOTH Environment.Name and Environment["Name"]
    public override bool TryGetValue(TemplateContext? context, SourceSpan span, string member, out object value)
    {
        // core: Fetch from OS
        var temp = Environment.GetEnvironmentVariable(member);

        if (temp is null)
        {
            throw new TemplatePropertyNotFoundException($"Environment.{member}", span);
        }

        if (temp.Length == 0)
        {
            throw new ScriptRuntimeException(span, $"Environment variable '{member}' is empty.");
        }

        value = temp;
        return true;
    }
}
