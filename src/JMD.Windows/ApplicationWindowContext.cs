using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using JMD.Core;

namespace JMD.Windows;

public sealed record ApplicationWindowContext(IntPtr Handle, uint ProcessId, string ApplicationKey, string ApplicationName,
    string ExecutablePath, string Title, Rectangle Bounds, Rectangle WorkingArea);

public static class ApplicationWindowReader
{
    public static ApplicationWindowContext? ReadForeground() => Read(GetForegroundWindow());

    public static ApplicationWindowContext? Read(IntPtr handle)
    {
        using var dpi = new WorkflowDpiScope();
        if (handle == IntPtr.Zero || !IsWindowVisible(handle) || IsIconic(handle) ||
            GetWindowThreadProcessId(handle, out var pid) == 0 || pid == Environment.ProcessId) return null;
        var windowClass = new StringBuilder(128); GetClassName(handle, windowClass, windowClass.Capacity);
        if (windowClass.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "#32768") return null;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            var name = process.ProcessName;
            var executable = "";
            var processHandle = OpenProcess(0x1000, false, pid);
            if (processHandle != IntPtr.Zero)
            {
                try
                {
                    var path = new StringBuilder(32768); var size = path.Capacity;
                    if (QueryFullProcessImageName(processHandle, 0, path, ref size)) executable = path.ToString();
                }
                finally { CloseHandle(processHandle); }
            }
            if (!GetClientRect(handle, out var rect)) return null;
            var origin = new Point(); if (!ClientToScreen(handle, ref origin)) return null;
            var bounds = new Rectangle(origin.X, origin.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
            if (bounds.Width <= 0 || bounds.Height <= 0) return null;
            var monitor = WorkflowWindowPreparation.Monitors().OrderByDescending(candidate =>
                IntersectionArea(candidate.Bounds, bounds)).FirstOrDefault();
            if (monitor is null) return null;
            var title = new StringBuilder(512); GetWindowText(handle, title, title.Capacity);
            return new(handle, pid, ApplicationToolboxPolicy.ApplicationKey(executable, name), name, executable, title.ToString(), bounds, monitor.WorkingArea);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    private static long IntersectionArea(Rectangle first, Rectangle second)
    { var area = Rectangle.Intersect(first, second); return (long)Math.Max(0, area.Width) * Math.Max(0, area.Height); }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr handle, ref Point point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr handle, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr handle, StringBuilder text, int count);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
