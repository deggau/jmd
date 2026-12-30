using System.Text.Json;
using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class WorkflowStudioPolicyTests
{
    [Fact]
    public void Recording_GroupsFieldEditsAndRestoresTheCorrectWindowBeforeEachApplication()
    {
        var session = new WorkflowRecordingSession();
        session.Add(new("Editor", new("SetControlValue", "id:title", "H")));
        session.Add(new("Editor", new("SetControlValue", "id:title", "Hello")));
        session.Add(new("Browser", new("Shortcut", "Ctrl+L")));
        session.Add(new("Browser", new("Type", "https://example.com")));
        session.Add(new("Editor", new("ClickControl", "name:Save")));

        Assert.Equal(["WaitWindow", "SetControlValue", "WaitWindow", "Shortcut", "Type", "WaitWindow", "ClickControl"], session.Steps.Select(step => step.Action));
        Assert.Equal("Hello", session.Steps[1].DisplayText);
        Assert.Equal(["Editor", "Browser", "Editor"], session.Steps.Where(step => step.Action == "WaitWindow").Select(step => step.Value));
    }

    [Fact]
    public void Recording_WindowObserverDoesNotCreateDuplicateWaitsOrSplitTyping()
    {
        var session = new WorkflowRecordingSession();
        session.Add(new("Editor", new("WaitWindow", "Editor")));
        session.Add(new("Editor", new("Type", "a")));
        session.Add(new("Editor", new("WaitWindow", "Editor")));
        session.Add(new("Editor", new("Type", "b")));

        Assert.Equal(["WaitWindow", "Type"], session.Steps.Select(step => step.Action));
        Assert.Equal("ab", session.Steps[1].Value);
    }

    [Fact]
    public void Recording_PauseExcludesInteractionsAndResumeIntroducesANewWindowBoundary()
    {
        var session = new WorkflowRecordingSession();
        session.Add(new("Editor", new("Type", "before")));
        session.SetPaused(true);
        Assert.False(session.Add(new("Editor", new("Type", "omitted"))));
        session.SetPaused(false);
        session.Add(new("Editor", new("Type", "after")));

        Assert.Equal(["WaitWindow", "Type", "WaitWindow", "Type"], session.Steps.Select(step => step.Action));
        Assert.DoesNotContain("omitted", JsonSerializer.Serialize(session.Steps));
    }

    [Fact]
    public void Recording_SensitiveEventsNeverEnterTheDraftOrGetMergedWithOtherTyping()
    {
        var session = new WorkflowRecordingSession();
        session.Add(new("Editor", new("Type", "before")));
        Assert.False(session.Add(new("Login", new("Type", "secret-password"), IsSensitive: true)));
        session.Add(new("Editor", new("Type", "after")));

        Assert.Equal(1, session.OmittedSensitiveEvents);
        Assert.DoesNotContain("secret-password", JsonSerializer.Serialize(session.Steps));
        Assert.Equal(2, session.Steps.Count(step => step.Action == "Type"));
    }

    [Fact]
    public void Recording_PreservesClearedFieldsAndSeparatesDifferentTargets()
    {
        var session = new WorkflowRecordingSession();
        session.Add(new("Editor", new("SetControlValue", "id:first", "value")));
        session.Add(new("Editor", new("SetControlValue", "id:first", "")));
        session.Add(new("Editor", new("SetControlValue", "id:second", "other")));

        Assert.Equal(3, session.Steps.Count);
        Assert.Equal("", session.Steps[1].DisplayText);
        Assert.Equal("id:second", session.Steps[2].Value);
    }

    [Fact]
    public void Recording_DoubleClickReplacesItsFirstClickInsteadOfInvokingThreeTimes()
    {
        var session = new WorkflowRecordingSession();
        session.Add(new("Files", new("ClickControl", "name:Document")));
        session.Add(new("Files", new("Click", "0.3,0.4", MouseAction: "DoubleClick")));
        var click = Assert.Single(session.Steps.Where(step => step.Action != "WaitWindow"));
        Assert.Equal("Click", click.Action);
        Assert.Equal("DoubleClick", click.MouseAction);
    }

    [Fact]
    public void Recording_RepeatedKeysSplitAtTheExecutorsRepeatLimit()
    {
        var session = new WorkflowRecordingSession();
        for (var i = 0; i < WorkflowRepeatPolicy.MaximumCount + 3; i++) session.Add(new("Editor", new("Key", "Tab")));
        Assert.Equal([100, 3], session.Steps.Where(step => step.Action == "Key").Select(step => step.RepeatCount));
    }

    [Fact]
    public void Recording_StopsAtItsLimitWithoutAddingADanglingWindowSwitch()
    {
        var session = new WorkflowRecordingSession();
        for (var i = 0; i < WorkflowRecordingSession.MaximumSteps - 2; i++) session.Add(new("", new("Wait", "1000")));
        session.Add(new("Editor", new("SetControlValue", "id:title", "value")));
        Assert.Equal(WorkflowRecordingSession.MaximumSteps, session.Steps.Count);
        session.Add(new("Editor", new("SetControlValue", "id:title", "updated")));
        Assert.Throws<InvalidOperationException>(() => session.Add(new("Browser", new("ClickControl", "name:Save"))));
        Assert.Equal("updated", session.Steps[^1].DisplayText);
        Assert.DoesNotContain(session.Steps, step => step.Action == "WaitWindow" && step.Value == "Browser");
    }

    [Fact]
    public void StudioImport_GivesEveryStepAnIdAndKeepsTypedTemplatesLiteral()
    {
        var imported = WorkflowStudioPolicy.ImportRecording(
        [new("Type", "{{this_is_literal}}"), new("SetControlValue", "id:field", "{{also_literal}}"), new("Click", "0.2,0.7", MouseAction: "RightClick")]);
        Assert.Equal(3, imported.Select(step => step.Id).Distinct().Count());
        Assert.All(imported.Take(2), step => Assert.True(step.RecordedLiteral));
        Assert.Equal("{{also_literal}}", imported[1].DisplayText);
        Assert.Equal("RightClick", imported[2].MouseAction);
        Assert.Equal(150, imported[2].DelayMilliseconds);
        Assert.Equal(10000, imported[0].TimeoutMilliseconds);
    }

    [Fact]
    public void StudioReorder_RejectsConnectionsThatWouldRunBackwardsOrLoseTheirDestination()
    {
        Assert.True(WorkflowStudioPolicy.HasValidForwardTargets(["a", "b", "c"], [("a", "c"), ("b", "c")]));
        Assert.False(WorkflowStudioPolicy.HasValidForwardTargets(["c", "b", "a"], [("a", "c")]));
        Assert.False(WorkflowStudioPolicy.HasValidForwardTargets(["a", "b"], [("a", "removed")]));
        Assert.False(WorkflowStudioPolicy.HasValidForwardTargets(["a", "a"], []));
        Assert.True(WorkflowStudioPolicy.HasValidForwardTargets(["a", "b"], [("a", "")]));
    }

    [Fact]
    public void ExistingStepJsonLoadsWithTheSameDefaultsAndCanBeSavedAgain()
    {
        var legacy = JsonSerializer.Deserialize<CustomWorkflowStep>("""
            {"Id":"old-step","Action":"IfControl","Value":"id:save","ControlCondition":"Enabled",
             "UseExplicitControlTargets":true,"TrueTargetStepId":"later","FalseTargetStepId":"fallback",
             "ChromeProfileDirectory":"Profile 2","InputMappings":"x={{y}}","OutputMappings":"result=value"}
            """)!;
        Assert.False(legacy.RecordedLiteral);
        Assert.Equal(1, legacy.RepeatCount);
        Assert.Equal(10000, legacy.TimeoutMilliseconds);
        var copy = JsonSerializer.Deserialize<CustomWorkflowStep>(JsonSerializer.Serialize(legacy))!;
        Assert.Equal("old-step", copy.Id);
        Assert.Equal("later", copy.TrueTargetStepId);
        Assert.Equal("fallback", copy.FalseTargetStepId);
        Assert.Equal("Profile 2", copy.ChromeProfileDirectory);
        Assert.Equal("x={{y}}", copy.InputMappings);
        Assert.Equal("result=value", copy.OutputMappings);
    }

    [Fact]
    public void DuplicatingAStepKeepsItsConfigurationAndOnlyRenewsItsOwnIdentity()
    {
        var source = new CustomWorkflowStep { Id = "original", Action = "IfVariable", Value = "result", TrueTargetStepId = "destination",
            RecordedLiteral = true, DisplayText = "literal", InputMappings = "x=one", OutputMappings = "y=two", RepeatCount = 3 };
        var same = source.Clone();
        Assert.Equal(JsonSerializer.Serialize(source), JsonSerializer.Serialize(same));
        var duplicate = source.Clone(renewId: true);
        Assert.NotEqual(source.Id, duplicate.Id);
        Assert.Equal("destination", duplicate.TrueTargetStepId);
        Assert.True(duplicate.RecordedLiteral);
        duplicate.DisplayText = "changed";
        Assert.Equal("literal", source.DisplayText);
    }

    [Fact]
    public void StudioPaletteOnlyCreatesActionsSupportedByTheExecutor()
        => Assert.All(WorkflowStudioPolicy.Actions, action => Assert.True(WorkflowStepActionPolicy.IsSupported(action.Action)));

    [Fact]
    public void Recording_ExplorerFileOpenReplacesTheSelectionClickWithAnExplicitPath()
    {
        var session = new WorkflowRecordingSession();
        session.Add(new("Documents", new("ClickControl", "name:Report.txt")));
        session.Add(new("Documents", new("OpenProgram", "\"C:\\Documents\\Report.txt\"", ReplacesPreviousClick: true)));
        var open = Assert.Single(session.Steps.Where(step => step.Action != "WaitWindow"));
        Assert.Equal("OpenProgram", open.Action);
        Assert.Equal("\"C:\\Documents\\Report.txt\"", open.Value);
    }

    [Theory]
    [InlineData("Ctrl+L")]
    [InlineData("Ctrl+Shift+Tab")]
    [InlineData("Alt+Tab")]
    [InlineData("Shift+Tab")]
    [InlineData("Win+E")]
    public void ShortcutReplayHoldsModifiersUntilTheMainKeyIsReleasedAndLeavesNoKeysDown(string shortcut)
    {
        Assert.True(ShortcutParser.TryParse(shortcut, out var binding, out _));
        var inputs = WorkflowShortcutPolicy.CreateInputs(binding!);
        var held = new Stack<ushort>();
        foreach (var input in inputs)
        {
            if (!input.IsKeyUp) held.Push(input.Key);
            else Assert.Equal(held.Pop(), input.Key);
        }
        Assert.Empty(held);
        Assert.Equal((ushort)binding!.VirtualKey, inputs[inputs.Count / 2 - 1].Key);
    }
}
