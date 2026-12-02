using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using Aion.Util.Dotnet;
using Aion.Util.Scriban;

namespace Aion.Data.Specs;

public record WorkflowSpec
{
    public required string Name { get; init; }

    public required bool Enabled { get; init; }

    public required string Cron { get; init; }

    public required IImmutableDictionary<string, string> Variables { get; init; }

    public required IImmutableList<StepSpec> Steps { get; init; }

    public required string? LoggerPath { get; init; }
}

public record StepSpec
{
    public required int Index { get; init; }

    public required bool Enabled { get; init; }

    public string? Name { get; init; }

    public required string FileName { get; init; }

    public required IImmutableList<string> Arguments { get; init; }

    public required IImmutableDictionary<string, string> Environment { get; init; }

    public required string WorkingDirectory { get; init; } = string.Empty;

    public required TimeSpan Timeout { get; init; }

    public ProcessStartInfo ToStartInfo(IImmutableList<TemplateVariable> templateVariables)
    {
        var scriptObject =
            templateVariables
                .Add(TemplateVariable.Step("Index", Index))
                .Add(TemplateVariable.Step("Name", Name))
                .ToScriptObject();

        return new ProcessStartInfo
        {
            FileName = RenderTemplate.String(FileName, scriptObject),
            Arguments = Arguments.Select(arg => RenderTemplate.String(arg, scriptObject).Trim()).Join(" ").Trim(),
            WorkingDirectory = WorkingDirectory,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }.Also(psi =>
        {
            foreach (var (name, value) in Environment.ToDictionary(x => x.Key, x => RenderTemplate.String(x.Value, scriptObject)))
            {
                psi.Environment[name] = value;
            }
        });
    }
}