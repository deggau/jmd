using System.Drawing;
using System.Text.Json;
using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class WorkflowWindowBoundsPolicyTests
{
    [Theory]
    [InlineData("100,200,1280,720", 100, 200, 1280, 720)]
    [InlineData("-1920,-200,1920,1080", -1920, -200, 1920, 1080)]
    [InlineData(" 0, 0, 1, 1 ", 0, 0, 1, 1)]
    public void BoundsAcceptPhysicalPixelsIncludingNegativeMonitorOrigins(string input, int x, int y, int width, int height)
    {
        Assert.True(WorkflowWindowBoundsPolicy.TryParse(input, out var bounds));
        Assert.Equal(new Rectangle(x, y, width, height), bounds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("100,200,1280")]
    [InlineData("100,200,1280,720,1")]
    [InlineData("100,200,0,720")]
    [InlineData("100,200,1280,-1")]
    [InlineData("1.5,200,1280,720")]
    [InlineData("2147483647,0,1,720")]
    [InlineData("0,2147483647,1280,1")]
    public void InvalidBoundsAreRejectedBeforeCallingWindows(string? input)
        => Assert.False(WorkflowWindowBoundsPolicy.TryParse(input, out _));

    [Fact]
    public void ResizeConfigurationSurvivesSavingLoadingAndDuplicating()
    {
        var original = new CustomWorkflowStep { Action = "ResizeWindow", Value = "process:notepad", WindowBounds = "-1920,0,1280,720" };
        var restored = JsonSerializer.Deserialize<CustomWorkflowStep>(JsonSerializer.Serialize(original))!;
        Assert.Equal(original.WindowBounds, restored.WindowBounds);
        var duplicate = restored.Clone(renewId: true);
        Assert.NotEqual(original.Id, duplicate.Id);
        Assert.Equal(original.WindowBounds, duplicate.WindowBounds);
        Assert.Equal(original.Value, duplicate.Value);
    }

    [Theory]
    [InlineData(-1920, -200, 1920, 1080, -1400, 320)]
    [InlineData(0, 0, 2560, 1440, 2150, 1200)]
    public void RecordedClickRoundTripsPhysicalPixelsWhenTheWindowMoves(int x, int y, int width, int height, int clickX, int clickY)
    {
        var recordedBounds = new Rectangle(x, y, width, height);
        var click = new Point(clickX, clickY);
        var serialized = WorkflowRelativePoint.FromScreenPoint(click, recordedBounds).ToString();
        Assert.True(WorkflowRelativePoint.TryParse(serialized, out var point));
        Assert.Equal(click, point.ToScreenPoint(recordedBounds));
        Assert.Equal(new Point(clickX + 200, clickY + 100), point.ToScreenPoint(new Rectangle(x + 200, y + 100, width, height)));
    }
}
