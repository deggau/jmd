using System.Drawing;

namespace JMD.Core;

public sealed record WorkflowWindowLayout(string Bounds, string MonitorDeviceName, string MonitorBounds, string State);

public static class WorkflowWindowPreparationPolicy
{
    public static Rectangle RestoreBounds(Rectangle captured, Rectangle capturedMonitor, Rectangle targetWorkArea)
    {
        if (captured.Width <= 0 || captured.Height <= 0 || targetWorkArea.Width <= 0 || targetWorkArea.Height <= 0)
            throw new ArgumentException("A janela e a área útil do monitor devem ter dimensões positivas.");
        var width = Math.Min(captured.Width, targetWorkArea.Width);
        var height = Math.Min(captured.Height, targetWorkArea.Height);
        var x = (long)targetWorkArea.X + captured.X - capturedMonitor.X;
        var y = (long)targetWorkArea.Y + captured.Y - capturedMonitor.Y;
        return new Rectangle((int)Math.Clamp(x, targetWorkArea.Left, (long)targetWorkArea.Right - width),
            (int)Math.Clamp(y, targetWorkArea.Top, (long)targetWorkArea.Bottom - height), width, height);
    }

    public static string FormatBounds(Rectangle bounds) => FormattableString.Invariant($"{bounds.X},{bounds.Y},{bounds.Width},{bounds.Height}");
}
