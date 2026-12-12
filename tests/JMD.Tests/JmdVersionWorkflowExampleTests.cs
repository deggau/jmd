using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class JmdVersionWorkflowExampleTests
{
    [Fact]
    public void Version_example_uses_generic_workflow_actions_only()
    {
        var steps = JmdVersionWorkflowExample.CreateSteps(@"C:\Program Files\JMD\JMD.exe");

        Assert.Equal("Mostrar versão do JMD", JmdVersionWorkflowExample.Name);
        Assert.Equal("OpenProgram", steps[0].Action);
        Assert.Contains(@"C:\Program Files\JMD\JMD.exe", steps[0].Value);
        Assert.Contains(steps, step => step.Action == "WaitControl" && step.Value == "id:ExtraButton");
        Assert.Contains(steps, step => step.Action == "WaitControl" && step.Value == "name:Sobre");
        Assert.Contains(steps, step => step.Action == "Focus" && step.Value == "id:ExtraButton");
        Assert.Contains(steps, step => step.Action == "Focus" && step.Value == "name:Sobre");
        Assert.Contains(steps, step => step.Action == "Key" && step.Value == "Enter");
        Assert.DoesNotContain(steps, step => step.Action == "Click");
        Assert.Contains("ReadControl", steps.Select(step => step.Action));
        Assert.Contains("Notify", steps.Select(step => step.Action));
        Assert.Contains("Speak", steps.Select(step => step.Action));
        Assert.DoesNotContain(steps, step => step.Action is "JmdCommand" or "RunCommand");
        Assert.All(steps, step => Assert.True(WorkflowStepActionPolicy.IsSupported(step.Action),
            $"A ação {step.Action} deixou de ser aceita pelos workflows."));
        Assert.Equal(steps.Count, steps.Select(step => step.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Version_example_captures_the_control_and_uses_the_value_in_notification_and_speech()
    {
        var steps = JmdVersionWorkflowExample.CreateSteps("JMD.exe");
        var read = Assert.Single(steps.Where(step => step.Action == "ReadControl"));
        Assert.Equal("id:AboutVersionText", read.Value);
        Assert.Equal("version", read.VariableName);
        Assert.Equal("Versão do JMD: {{version}}", Assert.Single(steps.Where(step => step.Action == "Notify")).Value);
        Assert.Equal("Versão atual {{version}}", Assert.Single(steps.Where(step => step.Action == "Speak")).Value);
    }
}
