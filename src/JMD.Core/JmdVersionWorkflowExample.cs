namespace JMD.Core;

/// <summary>Framework-neutral workflow steps used by the built-in JMD version example.</summary>
public sealed record WorkflowExampleStep(
    string Id,
    string Action,
    string Value = "",
    string VariableName = "",
    string ControlCondition = "Exists",
    string ExpectedControlValue = "",
    bool UseExplicitControlTargets = false,
    string TrueTargetStepId = "",
    string FalseTargetStepId = "",
    string JumpTargetStepId = "");

public static class JmdVersionWorkflowExample
{
    public const string Name = "Mostrar versão do JMD";

    public static IReadOnlyList<WorkflowExampleStep> CreateSteps(string executablePath)
    {
        var quotedExecutablePath = $"\"{executablePath.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
        return
        [
            new("jmd-version-open", "OpenProgram", quotedExecutablePath),
            new("jmd-version-open-menu", "Click", "0.88,0.07"),
            new("jmd-version-wait-menu", "Wait", "250"),
            new("jmd-version-about", "Click", "0.87,0.42"),
            new("jmd-version-wait-about", "Wait", "350"),
            new("jmd-version-read", "ReadControl", "id:AboutVersionText", "version"),
            new("jmd-version-notify", "Notify", "Versão do JMD: {{version}}"),
            new("jmd-version-speak", "Speak", "Versão atual {{version}}")
        ];
    }
}
