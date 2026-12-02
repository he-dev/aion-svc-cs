namespace Aion.Data.JobInputs;

public record WorkflowCustomInput
{
    public required string WorkflowName { get; init; }
    public required string[] WorkflowSteps { get; init; }
}