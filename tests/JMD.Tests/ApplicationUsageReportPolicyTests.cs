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
    public void ExpandAtBoundary_AcceleratesRangeAsPointerMovesFartherPastEdge()
    {
        var start = new DateTime(2026, 12, 23);
        var end = start.AddHours(1);
        var small = ApplicationUsageReportPolicy.ExpandAtBoundary(start, end, earlier: true, overshoot: .1);
        var large = ApplicationUsageReportPolicy.ExpandAtBoundary(start, end, earlier: true, overshoot: .2);

        Assert.Equal(end, small.End);
        Assert.Equal(end, large.End);
        Assert.True(start - large.Start > start - small.Start);
        Assert.Equal(start, ApplicationUsageReportPolicy.ExpandAtBoundary(start, end, earlier: true, overshoot: 0).Start);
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

    [Fact]
    public void GroupAudioDetails_UsesAudioSessionProcessInsteadOfFocusedBrowserSite()
    {
        var start = new DateTime(2026, 12, 23, 10, 0, 0);
        var groups = ApplicationUsageReportPolicy.GroupAudioDetails(
        [
            new("chrome", "Saída", start, start.AddMinutes(10), 600),
            new("spotify", "Saída", start, start.AddMinutes(4), 240)
        ]);

        Assert.Equal(["chrome", "spotify"], groups.Select(group => group.Name));
        Assert.Equal(600, groups[0].ActiveSeconds);
        Assert.Equal(240, groups[1].ActiveSeconds);
    }

    [Fact]
    public void GroupAudioDetails_DoesNotReplaceAudioSourceWithUnrelatedFocusedApplication()
    {
        var start = new DateTime(2026, 12, 23, 10, 0, 0);
        var groups = ApplicationUsageReportPolicy.GroupAudioDetails(
        [
            new("spotify", "Saída", start, start.AddMinutes(5), 300),
            new("chrome", "Saída", start, start.AddMinutes(5), 0)
        ]);

        var source = Assert.Single(groups);
        Assert.Equal("spotify", source.Name);
        Assert.Equal(300, source.ActiveSeconds);
        Assert.Empty(source.Contexts);
    }

    [Fact]
    public void GroupAudioDetails_OmitsGroupsWhoseAllocatedTimeIsZero()
    {
        var start = new DateTime(2026, 12, 23, 10, 0, 0);
        var groups = ApplicationUsageReportPolicy.GroupAudioDetails(
        [
            new("chrome", "Saída", start, start.AddSeconds(3), 1)
        ]);

        var group = Assert.Single(groups);
        Assert.Equal("chrome", group.Name);
        Assert.Equal(1, group.ActiveSeconds);
    }

    [Fact]
    public void GroupAudioDetails_UsesBrowserPluginSiteForAudioSource()
    {
        var start = new DateTime(2026, 12, 23, 10, 0, 0);
        var groups = ApplicationUsageReportPolicy.GroupAudioDetails(
        [
            new("Google Chrome", "Saída", start, start.AddMinutes(3), 180, "music.youtube.com"),
            new("Google Chrome", "Saída", start, start.AddMinutes(1), 60, "chat.google.com")
        ]);

        Assert.Equal(["Google Chrome · music.youtube.com", "Google Chrome · chat.google.com"], groups.Select(group => group.Name));
        Assert.Equal([180L, 60L], groups.Select(group => group.ActiveSeconds));
        Assert.Equal("Site: music.youtube.com · Navegador: Google Chrome", Assert.Single(groups[0].Contexts));
        Assert.Equal("Site: chat.google.com · Navegador: Google Chrome", Assert.Single(groups[1].Contexts));
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("Google Chrome")]
    [InlineData("msedge")]
    [InlineData("Microsoft Edge")]
    public void GroupAudioDetails_ExplainsMissingSitesWithoutInventingHistoricalDomains(string browser)
    {
        var start = new DateTime(2026, 12, 30, 10, 0, 0);
        var group = Assert.Single(ApplicationUsageReportPolicy.GroupAudioDetails(
            [new(browser, "Saída", start, start.AddMinutes(1), 60)]));

        Assert.Equal(browser, group.Name);
        Assert.Contains("registros antigos", Assert.Single(group.Contexts));
    }

    [Fact]
    public void GroupAudioDetails_ExplainsThatBrowserInputCannotBeAttributedToAnAudibleTab()
    {
        var start = new DateTime(2026, 12, 30, 10, 0, 0);
        var group = Assert.Single(ApplicationUsageReportPolicy.GroupAudioDetails(
            [new("chrome", "Entrada", start, start.AddMinutes(1), 60)]));

        Assert.Contains("microfone", Assert.Single(group.Contexts));
    }
}
