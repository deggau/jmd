using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class JmdUpdateWorkflowExampleTests
{
    [Fact]
    public void Example_checks_updates_with_the_running_jmd_and_has_no_external_path_prompt()
    {
        var steps = JmdUpdateWorkflowExample.CreateSteps();

        Assert.Equal("Verificar atualização do JMD", JmdUpdateWorkflowExample.Name);
        Assert.Equal("JmdCommand", steps[0].Action);
        Assert.Equal("CheckUpdates", steps[0].Value);
        Assert.Equal(JmdUpdateWorkflowExample.UpdateStateVariable, steps[0].VariableName);
        Assert.True(WorkflowJmdCommandPolicy.IsSupported(steps[0].Value));
        Assert.True(WorkflowJmdCommandPolicy.CapturesResult(steps[0].Value));
        Assert.All(steps, step => Assert.True(WorkflowStepActionPolicy.IsSupported(step.Action),
            $"A ação {step.Action} deixou de ser aceita pelos workflows."));
        Assert.DoesNotContain(steps, step => step.Action is "PromptVariable" or "OpenProgram" or "Open");
        Assert.Equal(steps.Count, steps.Select(step => step.Id).Distinct(StringComparer.Ordinal).Count());

        var indexes = steps.Select((step, index) => (step.Id, index))
            .ToDictionary(item => item.Id, item => item.index, StringComparer.Ordinal);
        foreach (var step in steps)
        {
            if (step.Action == "IfVariable" && step.UseExplicitControlTargets)
            {
                Assert.True(indexes.TryGetValue(step.TrueTargetStepId, out var trueIndex));
                Assert.True(trueIndex > indexes[step.Id]);
                Assert.True(indexes.TryGetValue(step.FalseTargetStepId, out var falseIndex));
                Assert.True(falseIndex > indexes[step.Id]);
            }
            else if (step.Action == "Jump")
            {
                Assert.True(indexes.TryGetValue(step.JumpTargetStepId, out var targetIndex));
                Assert.True(targetIndex > indexes[step.Id]);
            }
        }
    }

    [Theory]
    [InlineData("available", "Há uma atualização do JMD disponível. Abra a tela Sobre para instalar.")]
    [InlineData("current", "O JMD já está na versão mais recente.")]
    [InlineData("error", "Não foi possível consultar a atualização do JMD. Verifique a conexão e tente novamente.")]
    public void Example_routes_each_update_result_to_the_matching_spoken_message(string updateState, string expectedMessage)
    {
        var spokenMessages = RunExampleSteps(updateState);

        Assert.Contains(expectedMessage, spokenMessages);
        Assert.Contains("Consulta de atualização do JMD concluída.", spokenMessages);
        Assert.Equal(2, spokenMessages.Count);
        Assert.DoesNotContain(spokenMessages, message =>
            message != expectedMessage && message != "Consulta de atualização do JMD concluída.");
    }

    [Fact]
    public void Example_control_flow_rejects_missing_or_backward_targets()
    {
        var stepIds = JmdUpdateWorkflowExample.CreateSteps().Select(step => step.Id).ToArray();

        Assert.Throws<InvalidOperationException>(() =>
            WorkflowControlFlowPolicy.NextStepIndexAfterCondition(stepIds, 1, true, true,
                "missing-step", "jmd-update-check-current", 0));
        Assert.Throws<InvalidOperationException>(() =>
            WorkflowControlFlowPolicy.NextStepIndexAfterJump(stepIds, 3, "jmd-update-check"));
    }

    private static List<string> RunExampleSteps(string updateState)
    {
        var steps = JmdUpdateWorkflowExample.CreateSteps();
        var stepIds = steps.Select(step => step.Id).ToArray();
        var spokenMessages = new List<string>();
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [JmdUpdateWorkflowExample.UpdateStateVariable] = updateState
        };

        for (var stepIndex = 0; stepIndex < steps.Count; stepIndex++)
        {
            var step = steps[stepIndex];
            if (step.Action == "Speak")
                spokenMessages.Add(step.Value);
            else if (step.Action == "IfVariable")
            {
                variables.TryGetValue(step.Value, out var variableValue);
                Assert.True(Enum.TryParse<WorkflowVariableCondition>(step.ControlCondition, true, out var condition));
                var matches = WorkflowVariableConditionPolicy.Matches(variableValue, condition, step.ExpectedControlValue);
                var next = WorkflowControlFlowPolicy.NextStepIndexAfterCondition(stepIds, stepIndex, matches,
                    step.UseExplicitControlTargets, step.TrueTargetStepId, step.FalseTargetStepId, 0);
                if (next != stepIndex + 1) stepIndex = next - 1;
            }
            else if (step.Action == "Jump")
                stepIndex = WorkflowControlFlowPolicy.NextStepIndexAfterJump(stepIds, stepIndex, step.JumpTargetStepId) - 1;
            else
                Assert.Equal("JmdCommand", step.Action);
        }

        return spokenMessages;
    }
}
