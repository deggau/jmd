using System.Text.Json;
using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class WorkflowProductivityTests
{
    [Theory]
    [InlineData("Ctrl+'", 0xDE)]
    [InlineData("Ctrl+Oem3", 0xC0)]
    [InlineData("Ctrl+VK C0", 0xC0)]
    [InlineData("Ctrl+VK DE", 0xDE)]
    [InlineData("Ctrl+OemQuotes", 0xDE)]
    [InlineData("Ctrl+Oem102", 0xE2)]
    [InlineData("Ctrl++", 0xBB)]
    [InlineData("Ctrl+Backspace", 0x08)]
    [InlineData("Alt+Insert", 0x2D)]
    public void RecordedAndManualPunctuationShortcutsCanBeLoaded(string text, int expected)
    {
        Assert.True(ShortcutParser.TryParse(text, out var binding, out var error), error);
        Assert.Equal(expected, binding!.VirtualKey);
        Assert.True(ShortcutParser.TryParse(binding.ToString(), out var restored, out error), error);
        Assert.Equal(binding, restored);
    }

    [Fact]
    public void EveryRecordedVirtualKeyRoundTripsWithoutChangingThePhysicalKey()
    {
        for (var key = 1; key <= 255; key++)
        {
            var recorded = new ShortcutBinding(ShortcutModifiers.Control | ShortcutModifiers.Shift, key);
            Assert.True(ShortcutParser.TryParse(recorded.ToString(), out var restored, out var error), error);
            Assert.Equal(recorded, restored);
        }
    }

    [Theory]
    [InlineData("Ctrl+Typo+K")]
    [InlineData("Ctrl+VK 100")]
    [InlineData("Ctrl+VK 00")]
    [InlineData("Ctrl+UnknownKey")]
    public void InvalidModifiersAndCodesDoNotBecomeADifferentShortcut(string text)
        => Assert.False(ShortcutParser.TryParse(text, out _, out _));

    [Fact]
    public void CopyingABlockRemapsItsInternalBranchesAndPreservesConfiguration()
    {
        var source = new[]
        {
            new CustomWorkflowStep { Id = "condition", Action = "IfControl", TrueTargetStepId = "target", FalseTargetStepId = "external", Label = "Salvar?", Group = "Cadastro", RetryCount = 2, Breakpoint = true },
            new CustomWorkflowStep { Id = "target", Action = "ClickControl", Value = "id:save", Disabled = true, WaitForTarget = false }
        };
        var copies = WorkflowEditingPolicy.Duplicate(source);
        Assert.Equal(copies[1].Id, copies[0].TrueTargetStepId);
        Assert.Equal("external", copies[0].FalseTargetStepId);
        Assert.NotEqual(source[0].Id, copies[0].Id);
        Assert.Equal("target", source[0].TrueTargetStepId);
        Assert.True(copies[0].Breakpoint);
        Assert.True(copies[1].Disabled);
        Assert.False(copies[1].WaitForTarget);
        Assert.Equal(2, copies[0].RetryCount);
        var loaded = JsonSerializer.Deserialize<List<CustomWorkflowStep>>(JsonSerializer.Serialize(copies))!;
        Assert.Equal("Cadastro", loaded[0].Group);
        Assert.Equal("Salvar?", loaded[0].Label);
    }

    [Fact]
    public void ComponentInputsExcludeLocallyProducedValuesAndLiteralRecordedText()
    {
        CustomWorkflowStep[] steps =
        [
            new() { Action = "SetVariable", VariableName = "local", Value = "{{nome}}" },
            new() { Action = "Type", Value = "{{local}} {{email}} {{hora}}" },
            new() { Action = "Type", Value = "{{not_an_input}}", RecordedLiteral = true },
            new() { Action = "ForEach", VariableName = "item", Value = "{{lista}}" },
            new() { Action = "Type", Value = "{{item}}" }, new() { Action = "EndLoop" }
        ];
        Assert.Equal(["email", "lista", "nome"], WorkflowEditingPolicy.Inputs(steps));
    }

    [Fact]
    public void ExamplesHaveFreshIdsAndUsableComponentInputs()
    {
        foreach (var example in WorkflowEditingPolicy.Examples)
        {
            Assert.All(example.Steps, step => Assert.True(WorkflowStepActionPolicy.IsSupported(step.Action)));
            Assert.True(WorkflowEditingPolicy.TryLoopPairs(example.Steps, out _, out var error), error);
        }
        var form = WorkflowEditingPolicy.Examples.Single(example => example.Name == "Digitar nome e e-mail");
        Assert.Equal(["email", "nome"], WorkflowEditingPolicy.Inputs(form.Steps));
        Assert.DoesNotContain(WorkflowEditingPolicy.Duplicate(form.Steps), step => form.Steps.Any(original => original.Id == step.Id));
        var excel = WorkflowEditingPolicy.Examples.Single(example => example.Name.StartsWith("Excel"));
        Assert.Equal(["Home", "Down"], excel.Steps.Select(step => step.Value));
    }

    [Fact]
    public void LoopValidationRejectsUnbalancedBlocksAndCrossBoundaryBranches()
    {
        Assert.False(WorkflowEditingPolicy.TryLoopPairs([new() { Action = "EndLoop" }], out _, out _));
        Assert.False(WorkflowEditingPolicy.TryLoopPairs([new() { Action = "Repeat", Value = "2" }], out _, out _));
        CustomWorkflowStep[] steps =
        [new() { Id = "jump", Action = "Jump", JumpTargetStepId = "inside" }, new() { Action = "Repeat", Value = "2" },
            new() { Id = "inside", Action = "Key", Value = "Tab" }, new() { Action = "EndLoop" }];
        Assert.False(WorkflowEditingPolicy.TryLoopPairs(steps, out _, out _));
        steps[0].JumpTargetStepId = steps[1].Id;
        Assert.True(WorkflowEditingPolicy.TryLoopPairs(steps, out var pairs, out var error), error);
        Assert.Equal(3, pairs[1]); Assert.Equal(1, pairs[3]);
    }

    [Fact]
    public void ForEachRestoresAnExistingVariableAfterAllItems()
    {
        var variables = new Dictionary<string, string> { ["item"] = "original" };
        var loops = new WorkflowLoopState();
        var step = new CustomWorkflowStep { Action = "ForEach", VariableName = "item" };
        Assert.Equal(2, loops.Begin(step, 1, 4, "Ana\r\nBia", variables));
        Assert.Equal("Ana", variables["item"]);
        Assert.Equal(2, loops.End(4, variables)); Assert.Equal("Bia", variables["item"]);
        Assert.Equal(5, loops.End(4, variables)); Assert.Equal("original", variables["item"]);
    }

    [Fact]
    public void ZeroRepetitionsSkipTheBodyAndNestedLoopsKeepSeparateCounters()
    {
        var variables = new Dictionary<string, string>(); var loops = new WorkflowLoopState();
        var repeat = new CustomWorkflowStep { Action = "Repeat" };
        Assert.Equal(5, loops.Begin(repeat, 0, 4, "0", variables));
        Assert.Equal(1, loops.Begin(repeat, 0, 4, "2", variables));
        Assert.Equal(2, loops.Begin(repeat, 1, 3, "2", variables));
        Assert.Equal(2, loops.End(3, variables)); Assert.Equal(4, loops.End(3, variables));
        Assert.Equal(1, loops.End(4, variables)); Assert.Equal(5, loops.End(4, variables));
        Assert.Throws<InvalidOperationException>(() => loops.Begin(repeat, 0, 4, "10001", variables));
    }
}
