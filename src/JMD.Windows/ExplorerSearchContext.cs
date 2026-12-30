using System.Reflection;
using System.Runtime.InteropServices;
using JMD.Core;

namespace JMD.Windows;

public sealed record ExplorerSearchContext(IReadOnlyList<string> SelectedPaths, string? DirectoryPath)
{
    public static ExplorerSearchContext Capture(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero) return new([], null);
        object? shell = null, windows = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null || (shell = Activator.CreateInstance(type)) is null) return new([], null);
            windows = Member(shell, "Windows");
            if (windows is null) return new([], null);
            ExplorerSearchContext result = new([], null);
            var matches = 0;
            var count = Convert.ToInt32(Member(windows, "Count"));
            for (var index = 0; index < count; index++)
            {
                object? window = null, document = null, items = null;
                try
                {
                    window = Member(windows, "Item", index);
                    if (window is null || Convert.ToInt64(Member(window, "HWND")) != windowHandle.ToInt64()) continue;
                    // Explorer tabs can share an HWND. Clipboard capture supplies the active
                    // selection in that case; never choose an arbitrary inactive tab.
                    if (++matches > 1) return new([], null);
                    var directory = FileSearchContextPolicy.ParsePaths(Convert.ToString(Member(window, "LocationURL"))).FirstOrDefault();
                    document = Member(window, "Document");
                    var paths = new List<string>();
                    if (document is not null && (items = Member(document, "SelectedItems")) is not null)
                    {
                        var selectedCount = Convert.ToInt32(Member(items, "Count"));
                        for (var selectedIndex = 0; selectedIndex < selectedCount; selectedIndex++)
                        {
                            object? item = null;
                            try
                            {
                                item = Member(items, "Item", selectedIndex);
                                if (item is not null) paths.AddRange(FileSearchContextPolicy.ParsePaths(Convert.ToString(Member(item, "Path"))));
                            }
                            finally { Release(item); }
                        }
                    }
                    result = new(paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), directory);
                }
                finally { Release(items); Release(document); Release(window); }
            }
            return result;
        }
        catch (Exception exception) when (exception is COMException or InvalidComObjectException or TargetInvocationException or
            MissingMethodException or ArgumentException or InvalidCastException or FormatException or UnauthorizedAccessException)
        { return new([], null); }
        finally { Release(windows); Release(shell); }
    }

    private static object? Member(object target, string name, params object[] arguments) => target.GetType().InvokeMember(
        name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.GetProperty | BindingFlags.InvokeMethod, null, target, arguments);
    private static void Release(object? value) { if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
}
