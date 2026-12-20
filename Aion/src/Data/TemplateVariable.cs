namespace Aion.Data;

public record TemplateVariable(string Group, string Name, object? Value)
{
    public static TemplateVariable Repository(string name, object? value) => new(nameof(Repository), name, value);
    public static TemplateVariable Workflow(string name, object? value) => new(nameof(Workflow), name, value);
    public static TemplateVariable Step(string name, object? value) => new(nameof(Step), name, value);
    public static TemplateVariable Trace(string name, object? value) => new(nameof(Trace), name, value);
}