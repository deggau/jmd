using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using JMD.Core;

namespace JMD.Windows;

public sealed record WorkflowMonitor(string DeviceName, Rectangle Bounds, Rectangle WorkingArea, bool Primary);

public static class WorkflowWindowPreparation
{
    public static IReadOnlyList<WorkflowMonitor> Monitors()
    {
        using var dpi = new WorkflowDpiScope();
        var monitors = new List<WorkflowMonitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref NativeRect rectangle, IntPtr parameter) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info)) monitors.Add(new(info.Device, info.Monitor.Rectangle, info.WorkingArea.Rectangle, (info.Flags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    public static bool TryCapture(IntPtr window, out WorkflowWindowLayout? layout)
    {
        layout = null;
        using var dpi = new WorkflowDpiScope();
        var windowClass = new StringBuilder(64);
        GetClassName(window, windowClass, windowClass.Capacity);
        // Native menus and drop-down lists are transient surfaces, not windows
        // whose dimensions should be applied to their owning application.
        if (windowClass.ToString() is "#32768" or "ComboLBox") return false;
        if (!WorkflowWindowAutomation.TryGetBounds(window, out var bounds)) return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var monitor = MonitorFromWindow(window, 2);
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return false;
        layout = new(WorkflowWindowPreparationPolicy.FormatBounds(bounds), info.Device,
            WorkflowWindowPreparationPolicy.FormatBounds(info.WorkingArea.Rectangle), IsZoomed(window) ? "Maximized" : "Normal");
        return true;
    }

    public static bool Restore(IntPtr window, CustomWorkflowStep step, out bool usedFallback)
    {
        usedFallback = false;
        if (!WorkflowWindowBoundsPolicy.TryParse(step.WindowBounds, out var captured)) return false;
        var monitors = Monitors();
        var target = monitors.FirstOrDefault(monitor => monitor.DeviceName.Equals(step.MonitorDeviceName, StringComparison.OrdinalIgnoreCase));
        if (target is null && string.IsNullOrWhiteSpace(step.MonitorDeviceName) && TryCapture(window, out var current) && current is not null)
            target = monitors.FirstOrDefault(monitor => monitor.DeviceName == current.MonitorDeviceName);
        if (target is null)
        {
            if (!step.AllowMonitorFallback) throw new InvalidOperationException($"O monitor gravado ‘{step.MonitorDeviceName}’ não está conectado.");
            target = monitors.FirstOrDefault(monitor => monitor.Primary) ?? monitors.FirstOrDefault();
            usedFallback = true;
        }
        if (target is null) return false;
        var original = WorkflowWindowBoundsPolicy.TryParse(step.CapturedMonitorBounds, out var recordedMonitor) ? recordedMonitor : target.WorkingArea;
        var restored = WorkflowWindowPreparationPolicy.RestoreBounds(captured, original, target.WorkingArea);
        if (!WorkflowWindowAutomation.MoveAndResize(window, restored)) return false;
        return step.WindowState == "Maximized" ? WorkflowWindowAutomation.Maximize(window) : true;
    }

    public static async Task<bool> WaitUntilResponsiveAsync(IntPtr window, int timeoutMilliseconds, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        var details = WorkflowWindowAutomation.FindWindowByHandle(window);
        if (details is null) return false;
        using var process = Process.GetProcessById((int)details.ProcessId);
        do
        {
            token.ThrowIfCancellationRequested();
            var idle = true;
            try { idle = process.WaitForInputIdle(0); }
            catch (InvalidOperationException) { /* Some window hosts do not expose an input-idle event. */ }
            if (idle && WorkflowWindowAutomation.IsVisibleWindow(window) && !IsHungAppWindow(window) &&
                SendMessageTimeout(window, 0, UIntPtr.Zero, IntPtr.Zero, 0x0002, 50, out _) != IntPtr.Zero) return true;
            await Task.Delay(100, token);
        } while (watch.ElapsedMilliseconds < timeoutMilliseconds);
        return false;
    }

    public static async Task<bool> WaitForStableBoundsAsync(IntPtr window, int timeoutMilliseconds, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        var previous = Rectangle.Empty;
        var unchanged = 0;
        do
        {
            token.ThrowIfCancellationRequested();
            if (!WorkflowWindowAutomation.TryGetBounds(window, out var current)) return false;
            unchanged = current == previous ? unchanged + 1 : 0;
            if (unchanged >= 3) return true;
            previous = current;
            await Task.Delay(100, token);
        } while (watch.ElapsedMilliseconds < timeoutMilliseconds);
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle Rectangle => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, WorkingArea;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    private delegate bool MonitorCallback(IntPtr monitor, IntPtr context, ref NativeRect rectangle, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr context, IntPtr clip, MonitorCallback callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam, uint flags, uint timeout, out UIntPtr result);
}
