using System.Drawing;
using System.Text.Json;
using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class ApplicationToolboxPolicyTests
{
    [Fact]
    public void ShortcutHasTheRequestedDefaultAndDoesNotReplaceTextCaseShortcuts()
    {
        Assert.Equal("Ctrl+Alt+U", ShortcutDefaults.ForCommand("applicationToolbox"));
        Assert.True(ShortcutParser.TryParse(ShortcutDefaults.ForCommand("applicationToolbox"), out var toolbox, out _));
        Assert.True(ShortcutParser.TryParse(ShortcutDefaults.ForCommand("upperCase"), out var upper, out _));
        Assert.NotEqual(toolbox, upper);
    }

    [Fact]
    public void ExecutableIdentityIsStableAcrossCaseAndDoesNotMergeDifferentInstallations()
    {
        var first = ApplicationToolboxPolicy.ApplicationKey(@"C:\Apps\Code.exe", "Code");
        var second = ApplicationToolboxPolicy.ApplicationKey("c:/apps/CODE.EXE", "Different title");
        Assert.Equal(first, second);
        Assert.NotEqual(first, ApplicationToolboxPolicy.ApplicationKey(@"D:\Apps\Code.exe", "Code"));
        Assert.Equal("process:code", ApplicationToolboxPolicy.ApplicationKey(null, "Code"));
        Assert.Empty(ApplicationToolboxPolicy.ApplicationKey(null, null));
    }

    [Fact]
    public void ToolboxAppearsOnlyForItsEnabledApplicationAndNeverDuringConfiguration()
    {
        var profile = new ApplicationToolboxProfile { ApplicationKey = "exe:c:\\code.exe" };
        Assert.True(ApplicationToolboxPolicy.ShouldShow(profile, "EXE:C:\\CODE.EXE", false, true));
        Assert.False(ApplicationToolboxPolicy.ShouldShow(profile, "exe:c:\\excel.exe", false, true));
        Assert.False(ApplicationToolboxPolicy.ShouldShow(profile, profile.ApplicationKey, true, true));
        Assert.False(ApplicationToolboxPolicy.ShouldShow(profile, profile.ApplicationKey, false, false));
        Assert.False(ApplicationToolboxPolicy.ShouldShow(null, profile.ApplicationKey, false, true));
        profile.Enabled = false;
        Assert.False(ApplicationToolboxPolicy.ShouldShow(profile, profile.ApplicationKey, false, true));
        profile.Enabled = true; profile.ApplicationKey = "";
        Assert.False(ApplicationToolboxPolicy.ShouldShow(profile, "", false, true));
    }

    [Fact]
    public void ScopedWorkflowsCannotRunInOtherApplicationsButGlobalCommandsRemainAvailable()
    {
        Assert.True(ApplicationToolboxPolicy.Matches("", "exe:c:\\excel.exe"));
        Assert.True(ApplicationToolboxPolicy.Matches("exe:c:\\code.exe", "EXE:C:\\CODE.EXE"));
        Assert.False(ApplicationToolboxPolicy.Matches("exe:c:\\code.exe", "exe:c:\\excel.exe"));
        Assert.False(ApplicationToolboxPolicy.Matches("exe:c:\\code.exe", null));
    }

    [Fact]
    public void DraggedAnchorFollowsWindowMovementAndKeepsTheRightEdgeOnResize()
    {
        var monitor = new Rectangle(0, 0, 2560, 1400); var size = new Size(60, 200);
        var original = new Rectangle(100, 100, 1000, 800);
        var point = ApplicationToolboxPolicy.Position(original, monitor, size, 1, .5);
        Assert.Equal(new Point(1032, 400), point);
        var anchor = ApplicationToolboxPolicy.CaptureAnchor(original, monitor, new Rectangle(point, size));
        Assert.Equal(1d, anchor.X); Assert.Equal(.5, anchor.Y);
        Assert.Equal(new Point(1232, 500), ApplicationToolboxPolicy.Position(new Rectangle(300, 200, 1000, 800), monitor, size, anchor.X, anchor.Y));
        Assert.Equal(new Point(1432, 550), ApplicationToolboxPolicy.Position(new Rectangle(300, 200, 1200, 900), monitor, size, anchor.X, anchor.Y));
    }

    [Fact]
    public void ToolboxStaysInsideTheWorkingAreaOnNegativeAndPartlyOffscreenWindows()
    {
        var monitor = new Rectangle(-1920, 0, 1920, 1040); var size = new Size(100, 300);
        var point = ApplicationToolboxPolicy.Position(new Rectangle(-2100, -100, 1500, 1000), monitor, size, 0, 0);
        Assert.True(monitor.Contains(new Rectangle(point, size)));
        Assert.Equal(new Point(-1912, 8), point);
        var oversized = ApplicationToolboxPolicy.Position(new Rectangle(-1920, 0, 10, 10), monitor, size, double.NaN, double.PositiveInfinity);
        Assert.True(monitor.Contains(new Rectangle(oversized, size)));
    }

    [Fact]
    public void ConfigurationIsAnIndependentDraftAndPersistsOrderLabelsVisibilityAndAnchors()
    {
        var profile = new ApplicationToolboxProfile { ApplicationKey = "exe:c:\\code.exe", ApplicationName = "Code", AnchorX = .3, AnchorY = .7,
            Enabled = false, ShowLabels = true, Vertical = false, ButtonScale = 1.5, MaximumWidth = 380, MaximumHeight = 640,
            BackgroundColor = "#173D65", Buttons = [new() { CommandId = "selection", Label = "SQL" }, new() { CommandId = "custom:one" }] };
        var draft = profile.Clone(); draft.Buttons[0].Label = "Changed";
        Assert.Equal("SQL", profile.Buttons[0].Label);
        Assert.Equal(1.5, draft.ButtonScale); Assert.Equal(380, draft.MaximumWidth); Assert.Equal(640, draft.MaximumHeight);
        Assert.Equal("#173D65", draft.BackgroundColor);
        draft.ButtonScale = .6; draft.BackgroundColor = "#FFFFFF";
        Assert.Equal(1.5, profile.ButtonScale); Assert.Equal("#173D65", profile.BackgroundColor);
        var saved = JsonSerializer.Deserialize<ApplicationToolboxProfile>(JsonSerializer.Serialize(profile))!;
        Assert.False(saved.Enabled); Assert.False(saved.Vertical); Assert.True(saved.ShowLabels);
        Assert.Equal(.3, saved.AnchorX); Assert.Equal(.7, saved.AnchorY);
        Assert.Equal(["selection", "custom:one"], saved.Buttons.Select(button => button.CommandId));
        Assert.Equal("SQL", saved.Buttons[0].Label);
        Assert.Equal(1.5, saved.ButtonScale); Assert.Equal(380, saved.MaximumWidth); Assert.Equal(640, saved.MaximumHeight);
        Assert.Equal("#173D65", saved.BackgroundColor);
    }

    [Fact]
    public void ExistingProfilesKeepTheirOriginalSizeAndColor()
    {
        var profile = JsonSerializer.Deserialize<ApplicationToolboxProfile>("{\"ApplicationName\":\"Code\",\"Buttons\":[]}")!;
        ApplicationToolboxPolicy.NormalizeProfile(profile);
        Assert.Equal(1, profile.ButtonScale); Assert.Equal(650, profile.MaximumWidth); Assert.Equal(500, profile.MaximumHeight);
        Assert.Equal(ApplicationToolboxProfile.DefaultBackgroundColor, profile.BackgroundColor);
    }

    [Fact]
    public void InvalidAppearanceValuesAreRepairedAndExtremeSizesAreLimited()
    {
        var profile = new ApplicationToolboxProfile { ButtonScale = double.NaN, MaximumWidth = double.PositiveInfinity,
            MaximumHeight = double.NegativeInfinity, BackgroundColor = "transparent" };
        ApplicationToolboxPolicy.NormalizeProfile(profile);
        Assert.Equal(1, profile.ButtonScale); Assert.Equal(650, profile.MaximumWidth); Assert.Equal(500, profile.MaximumHeight);
        Assert.Equal(ApplicationToolboxProfile.DefaultBackgroundColor, profile.BackgroundColor);
        profile.ButtonScale = 20; profile.MaximumWidth = 10000; profile.MaximumHeight = -2;
        ApplicationToolboxPolicy.NormalizeProfile(profile);
        Assert.Equal(2, profile.ButtonScale); Assert.Equal(1200, profile.MaximumWidth); Assert.Equal(100, profile.MaximumHeight);
        Assert.Equal(.6, ApplicationToolboxPolicy.NormalizeScale(-1));
    }

    [Theory]
    [InlineData("#ff00aa", "#FF00AA")]
    [InlineData("#FFFFFF", "#FFFFFF")]
    [InlineData("#000000", "#000000")]
    [InlineData("#GGGGGG", "#1D2129")]
    [InlineData("#fff", "#1D2129")]
    [InlineData(null, "#1D2129")]
    [InlineData("#12345678", "#1D2129")]
    public void ColorsAcceptOnlyOpaqueRgbHex(string? color, string expected)
        => Assert.Equal(expected, ApplicationToolboxPolicy.NormalizeColor(color));

    [Fact]
    public void CorruptedProfileValuesAreNormalizedWithoutDuplicatingCommands()
    {
        var profile = new ApplicationToolboxProfile { AnchorX = double.NaN, AnchorY = 20,
            Buttons = [new() { CommandId = "" }, new() { CommandId = "clipboard" }, new() { CommandId = "clipboard", Label = "duplicate" }] };
        ApplicationToolboxPolicy.NormalizeProfile(profile);
        Assert.Equal(0, profile.AnchorX); Assert.Equal(1, profile.AnchorY); Assert.Single(profile.Buttons);
        profile.Buttons = Enumerable.Range(0, 80).Select(index => new ApplicationToolboxButton { CommandId = $"command:{index}" }).ToList();
        ApplicationToolboxPolicy.NormalizeProfile(profile);
        Assert.Equal(ApplicationToolboxPolicy.MaximumButtons, profile.Buttons.Count);
    }
}
