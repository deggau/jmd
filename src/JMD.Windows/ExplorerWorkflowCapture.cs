using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace JMD.Windows;

internal static class ExplorerWorkflowCapture
{
    // Fall back to the recorded double click when multiple Explorer tabs/windows
    // match the handle: choosing an arbitrary COM document could open the wrong file.
    public static string? TryGetSingleSelectedPath(IntPtr windowHandle)
    {
        object? shell = null, windows = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null || (shell = Activator.CreateInstance(type)) is null) return null;
            windows = Member(shell, "Windows");
            if (windows is null) return null;
            string? selected = null;
            var matches = 0;
            var count = Convert.ToInt32(Member(windows, "Count"));
            for (var i = 0; i < count; i++)
            {
                object? window = null, document = null, items = null, item = null;
                try
                {
                    window = Member(windows, "Item", i);
                    if (window is null || Convert.ToInt64(Member(window, "HWND")) != windowHandle.ToInt64()) continue;
                    if (++matches > 1) return null;
                    document = Member(window, "Document");
                    if (document is null || (items = Member(document, "SelectedItems")) is null || Convert.ToInt32(Member(items, "Count")) != 1) continue;
                    item = Member(items, "Item", 0);
                    var path = item is null ? null : Convert.ToString(Member(item, "Path"));
                    if (!string.IsNullOrWhiteSpace(path) && (File.Exists(path) || Directory.Exists(path))) selected = path;
                }
                finally { Release(item); Release(items); Release(document); Release(window); }
            }
            return selected;
        }
        catch (Exception exception) when (exception is COMException or InvalidComObjectException or TargetInvocationException or
            MissingMethodException or ArgumentException or InvalidCastException or FormatException or UnauthorizedAccessException)
        { return null; }
        finally { Release(windows); Release(shell); }
    }

    private static object? Member(object target, string name, params object[] arguments)
        => target.GetType().InvokeMember(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.GetProperty | BindingFlags.InvokeMethod, null, target, arguments);
    private static void Release(object? value) { if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
}
