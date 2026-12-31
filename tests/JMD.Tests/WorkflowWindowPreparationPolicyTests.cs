using System.Drawing;
using System.Text.Json;
using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class WorkflowWindowPreparationPolicyTests
{
    [Fact]
    public void MovingTheMonitorPreservesTheOffsetInsideItsWorkingArea()
    {
        var result = WorkflowWindowPreparationPolicy.RestoreBounds(new Rectangle(-1800, 100, 1000, 700),
            new Rectangle(-1920, 0, 1920, 1040), new Rectangle(2560, 40, 1920, 1040));
        Assert.Equal(new Rectangle(2680, 140, 1000, 700), result);
    }

    [Fact]
    public void ADisconnectedMonitorCanFallBackWithoutPlacingTheWindowOffscreen()
    {
        var result = WorkflowWindowPreparationPolicy.RestoreBounds(new Rectangle(3000, 600, 1600, 900),
            new Rectangle(1920, 0, 2560, 1400), new Rectangle(0, 0, 1366, 728));
        Assert.Equal(new Rectangle(0, 0, 1366, 728), result);
    }

    [Fact]
    public void RestoredGeometryClampsAgainstTaskbarAndWorkingAreaEdges()
    {
        var result = WorkflowWindowPreparationPolicy.RestoreBounds(new Rectangle(1800, 1000, 500, 400),
            new Rectangle(0, 0, 1920, 1080), new Rectangle(40, 0, 1880, 1040));
        Assert.Equal(new Rectangle(1420, 640, 500, 400), result);
    }

    [Fact]
    public void RecordingImportsMonitorStateAndInfersReadinessFromTheFirstInteraction()
    {
        var session = new WorkflowRecordingSession();
        session.Add(new("Cadastro", new("WaitWindow", "Cadastro")));
        session.Add(new("Cadastro", new("PrepareWindow", "Cadastro", WindowBounds: "100,100,1200,800",
            MonitorDeviceName: "DISPLAY2", CapturedMonitorBounds: "0,0,1920,1040", WindowState: "Maximized")));
        session.Add(new("Cadastro", new("Focus", "id:nome")));
        var imported = WorkflowStudioPolicy.ImportRecording(session.Steps);
        Assert.Equal(["WaitWindow", "PrepareWindow", "Focus"], imported.Select(step => step.Action));
        var preparation = imported[1];
        Assert.Equal("id:nome", preparation.ReadyControl);
        Assert.Equal("DISPLAY2", preparation.MonitorDeviceName);
        Assert.Equal("Maximized", preparation.WindowState);
        var restored = JsonSerializer.Deserialize<CustomWorkflowStep>(JsonSerializer.Serialize(preparation))!;
        Assert.Equal(preparation.CapturedMonitorBounds, restored.CapturedMonitorBounds);
        Assert.Equal(preparation.WindowBounds, restored.WindowBounds);
        Assert.True(restored.AllowMonitorFallback);
    }

    [Fact]
    public void PreparationDoesNotWaitForAControlThatOnlyAppearsAfterAClickOrInAnotherWindow()
    {
        var imported = WorkflowStudioPolicy.ImportRecording(
        [new("PrepareWindow", "Editor", WindowBounds: "0,0,1000,800"), new("Click", "0.1,0.2"), new("Focus", "id:after-click"),
            new("PrepareWindow", "Editor", WindowBounds: "0,0,1000,800"), new("WaitWindow", "Other"), new("Focus", "id:other")]);
        Assert.Empty(imported[0].ReadyControl);
        Assert.Empty(imported[3].ReadyControl);
    }
}
