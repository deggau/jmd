namespace JMD.Core;

public sealed class CustomWorkflowStep
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Action { get; set; } = "";
    public string Value { get; set; } = "";
    public string VariableName { get; set; } = "";
    public string DisplayText { get; set; } = "";
    public bool RecordedLiteral { get; set; }
    public int DelayMilliseconds { get; set; }
    public int RepeatCount { get; set; } = 1;
    public int TimeoutMilliseconds { get; set; } = 10000;
    public string MonitorDeviceName { get; set; } = string.Empty;
    public string WindowBounds { get; set; } = string.Empty;
    public string WindowState { get; set; } = "Normal";
    public string CapturedMonitorBounds { get; set; } = string.Empty;
    public string ReadyControl { get; set; } = string.Empty;
    public bool AllowMonitorFallback { get; set; } = true;
    public string Label { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public bool Disabled { get; set; }
    public bool Breakpoint { get; set; }
    public bool WaitForTarget { get; set; } = true;
    public int RetryCount { get; set; }
    public string ControlCondition { get; set; } = "Exists";
    public int SkipStepsWhenFalse { get; set; } = 1;
    public bool UseExplicitControlTargets { get; set; }
    public string TrueTargetStepId { get; set; } = string.Empty;
    public string FalseTargetStepId { get; set; } = string.Empty;
    public string ExpectedControlValue { get; set; } = string.Empty;
    public string JumpTargetStepId { get; set; } = string.Empty;
    public string MouseAction { get; set; } = "LeftClick";
    public string ChromeProfileDirectory { get; set; } = string.Empty;
    public string InputMappings { get; set; } = string.Empty;
    public string OutputMappings { get; set; } = string.Empty;
    public CustomWorkflowStep Clone(bool renewId = false)
    {
        var copy = (CustomWorkflowStep)MemberwiseClone();
        if (renewId) copy.Id = Guid.NewGuid().ToString("N");
        return copy;
    }
}
