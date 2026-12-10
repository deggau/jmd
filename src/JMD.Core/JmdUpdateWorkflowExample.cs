namespace JMD.Core;

/// <summary>Framework-neutral steps used by the built-in JMD update-check workflow example.</summary>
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

public static class JmdUpdateWorkflowExample
{
    public const string Name = "Verificar atualização do JMD";
    public const string UpdateStateVariable = "updateState";

    public static IReadOnlyList<WorkflowExampleStep> CreateSteps()
    {
        const string checkCurrent = "jmd-update-check-current";
        const string availableMessage = "jmd-update-available-message";
        const string currentMessage = "jmd-update-current-message";
        const string errorMessage = "jmd-update-error-message";
        const string finish = "jmd-update-finish";

        static WorkflowExampleStep VariableCondition(string id, string condition, string expected, string yes, string no) => new(
            Id: id,
            Action: "IfVariable",
            Value: UpdateStateVariable,
            ControlCondition: condition,
            ExpectedControlValue: expected,
            UseExplicitControlTargets: true,
            TrueTargetStepId: yes,
            FalseTargetStepId: no);

        return
        [
            new("jmd-update-check", "JmdCommand", "CheckUpdates", UpdateStateVariable),
            VariableCondition("jmd-update-check-available", "Equals", "available", availableMessage, checkCurrent),
            new(availableMessage, "Speak", "Há uma atualização do JMD disponível. Abra a tela Sobre para instalar."),
            new("jmd-update-jump-finish-available", "Jump", JumpTargetStepId: finish),
            VariableCondition(checkCurrent, "Equals", "current", currentMessage, errorMessage),
            new(currentMessage, "Speak", "O JMD já está na versão mais recente."),
            new("jmd-update-jump-finish-current", "Jump", JumpTargetStepId: finish),
            new(errorMessage, "Speak", "Não foi possível consultar a atualização do JMD. Verifique a conexão e tente novamente."),
            new(finish, "Speak", "Consulta de atualização do JMD concluída.")
        ];
    }
}
