using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;
using JMD.Core;
using JMD.Windows;

namespace JMD.App;

internal static class WorkflowTargetPreview
{
    public static Rectangle? Bounds(IntPtr handle, CustomWorkflowStep step)
    {
        if (step.Action == "Click")
        {
            if (!WorkflowRelativePoint.TryParse(step.Value, out var point) || !WorkflowWindowAutomation.TryGetBounds(handle, out var windowBounds)) return null;
            var screenPoint = point.ToScreenPoint(windowBounds);
            return new Rectangle(screenPoint.X - 12, screenPoint.Y - 12, 24, 24);
        }
        if (!WorkflowControlIdentifierPolicy.TryParse(step.Value, out var identifier) || identifier is null) return null;
        var property = identifier.Kind == WorkflowControlIdentifierKind.AutomationId ? AutomationElement.AutomationIdProperty : AutomationElement.NameProperty;
        var controls = AutomationElement.FromHandle(handle).FindAll(TreeScope.Descendants,
            new PropertyCondition(property, identifier.Value, PropertyConditionFlags.IgnoreCase));
        if (controls.Count != 1) return null;
        var bounds = controls[0].Current.BoundingRectangle;
        return bounds.IsEmpty ? null : new Rectangle((int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height);
    }

    public static void Show(Rectangle bounds)
    {
        var window = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent, Topmost = true, ShowActivated = false, ShowInTaskbar = false,
            IsHitTestVisible = false, Width = Math.Max(1, bounds.Width), Height = Math.Max(1, bounds.Height),
            Content = new System.Windows.Controls.Border { BorderBrush = System.Windows.Media.Brushes.LimeGreen, BorderThickness = new Thickness(3) } };
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20 | 0x08000000);
            WorkflowWindowAutomation.MoveAndResize(handle, bounds);
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => { timer.Stop(); window.Close(); };
        window.Closed += (_, _) => timer.Stop();
        window.Show(); timer.Start();
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr handle, int index, int value);
}
