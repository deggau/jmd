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
    string JumpTargetStepId = "",
    int TimeoutMilliseconds = 10000);

public static class JmdVersionWorkflowExample
{
    public const string Name = "Mostrar versão do JMD";

    public static IReadOnlyList<WorkflowExampleStep> CreateSteps(string executablePath)
    {
        var quotedExecutablePath = $"\"{executablePath.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
        return
        [
            new("jmd-version-open", "OpenProgram", quotedExecutablePath),
            new("jmd-version-wait-menu-button", "WaitControl", "id:ExtraButton"),
            new("jmd-version-focus-menu-button", "Focus", "id:ExtraButton"),
            new("jmd-version-open-menu", "Key", "Enter"),
            new("jmd-version-wait-about-menu-item", "WaitControl", "name:Sobre"),
            new("jmd-version-focus-about-menu-item", "Focus", "name:Sobre"),
            new("jmd-version-open-about", "Key", "Enter"),
            new("jmd-version-wait-about", "WaitControl", "id:AboutVersionText"),
            new("jmd-version-read", "ReadControl", "id:AboutVersionText", "version"),
            new("jmd-version-notify", "Notify", "Versão do JMD: {{version}}"),
            new("jmd-version-speak", "Speak", "Versão atual {{version}}")
        ];
    }
}
