using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace JMD.App;

internal static class WindowDragBehavior
{
    public static void Attach(Window window, FrameworkElement titleArea)
    {
        titleArea.Cursor = System.Windows.Input.Cursors.SizeAll;
        if (titleArea is TextBlock textBlock) textBlock.Background = System.Windows.Media.Brushes.Transparent;
        titleArea.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) window.DragMove();
        };
    }
}
