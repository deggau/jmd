using System.Runtime.InteropServices;

namespace JMD.Windows;

// Hooks and UI Automation use physical screen pixels. Keep Win32 geometry in
// that same coordinate space without changing the WPF thread's permanent DPI mode.
public sealed class WorkflowDpiScope : IDisposable
{
    private readonly IntPtr _previous = SetThreadDpiAwarenessContext(new IntPtr(-4));

    public void Dispose()
    {
        if (_previous != IntPtr.Zero) SetThreadDpiAwarenessContext(_previous);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
