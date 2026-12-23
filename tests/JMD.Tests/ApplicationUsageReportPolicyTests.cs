using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class ApplicationUsageReportPolicyTests
{
    [Fact]
    public void Zoom_MapsSelectedFractionsToNewFullViewport()
    {
        var start = new DateTime(2026, 12, 23, 0, 0, 0);
        var end = start.AddDays(1);

        var zoom = ApplicationUsageReportPolicy.Zoom(start, end, .25, .75);

        Assert.Equal(start.AddHours(6), zoom.Start);
        Assert.Equal(start.AddHours(18), zoom.End);
    }

    [Fact]
    public void Shift_MovesWholeViewportBeyondOriginalFilter()
    {
        var start = new DateTime(2026, 12, 23);
        var end = start.AddDays(1);

        var previous = ApplicationUsageReportPolicy.Shift(start, end, -1);
        var next = ApplicationUsageReportPolicy.Shift(previous.Start, previous.End, 1);

        Assert.Equal(start.AddDays(-1), previous.Start);
        Assert.Equal(start, previous.End);
        Assert.Equal((start, end), next);
    }

    [Fact]
    public void DetailedIdentity_UsesBrowserSiteAndProvidesFallbackForOldRecords()
    {
        var googleChat = ApplicationUsageReportPolicy.GetDetailedIdentity("chrome", "Variação de título - Google Chrome", "chat.google.com");
        var legacy = ApplicationUsageReportPolicy.GetDetailedIdentity("chrome", "Google Chat - Conversa 123 - Google Chrome", "");

        Assert.Equal("Google Chat", googleChat.Name);
        Assert.Equal("Navegador: chrome · chat.google.com", googleChat.Context);
        Assert.Equal("Google Chat", legacy.Name);
        Assert.Contains("título da janela", legacy.Context);
    }

    [Fact]
    public void DetailsModeSelectsDetailsScrollViewer()
    {
        Assert.True(ApplicationUsageReportPolicy.IsDetailsVisible(detailsMode: true));
        Assert.False(ApplicationUsageReportPolicy.IsDetailsVisible(detailsMode: false));
    }

    [Fact]
    public void GroupDetails_CombinesSameSiteAcrossBrowsersAndOrdersByFocusTime()
    {
        var groups = ApplicationUsageReportPolicy.GroupDetails(
        [
            new("chrome", "Chat - Google Chrome", "chat.google.com", 60, 3),
            new("msedge", "Another title - Microsoft Edge", "chat.google.com", 40, 2),
            new("chrome", "Mail - Google Chrome", "mail.google.com", 150, 1)
        ]);

        Assert.Equal(["Gmail", "Google Chat"], groups.Select(group => group.Name));
        Assert.Equal(100, groups[1].ActiveSeconds);
        Assert.Equal(5, groups[1].Interactions);
        Assert.Equal(2, groups[1].Contexts.Count);
    }

    [Fact]
    public void MouseScrollPolicy_CountsVerticalAndHorizontalWheelMessages()
    {
        Assert.True(ApplicationUsageReportPolicy.IsMouseScrollMessage(0x020A));
        Assert.True(ApplicationUsageReportPolicy.IsMouseScrollMessage(0x020E));
        Assert.False(ApplicationUsageReportPolicy.IsMouseScrollMessage(0x0201));
    }
}
