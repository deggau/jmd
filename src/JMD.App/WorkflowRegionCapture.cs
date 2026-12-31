using Rectangle = System.Windows.Shapes.Rectangle;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Point = System.Windows.Point;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;

namespace JMD.App;

internal sealed class WorkflowRegionCapture : Window
{
    private readonly Canvas _canvas = new();
    private readonly Rectangle _selection = new() { Stroke = Brushes.LimeGreen, StrokeThickness = 2, Fill = Brushes.Transparent };
    private Point? _start;
    public System.Drawing.Rectangle? SelectedBounds { get; private set; }

    public WorkflowRegionCapture()
    {
        Title = "Selecionar região · Esc cancela";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = new SolidColorBrush(Color.FromArgb(45, 0, 0, 0));
        Topmost = true; ShowInTaskbar = false; Cursor = System.Windows.Input.Cursors.Cross;
        Left = SystemParameters.VirtualScreenLeft; Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth; Height = SystemParameters.VirtualScreenHeight;
        SourceInitialized += (_, _) =>
        {
            var bounds = System.Windows.Forms.Screen.AllScreens.Select(screen => screen.Bounds).Aggregate(System.Drawing.Rectangle.Union);
            JMD.Windows.WorkflowWindowAutomation.MoveAndResize(new System.Windows.Interop.WindowInteropHelper(this).Handle, bounds);
        };
        Content = _canvas; _canvas.Children.Add(_selection);
        var hint = new TextBlock { Text = "Arraste para selecionar a região. Esc cancela.", Background = Brushes.Black,
            Foreground = Brushes.White, Padding = new Thickness(10), FontSize = 16, IsHitTestVisible = false };
        Canvas.SetLeft(hint, 20); Canvas.SetTop(hint, 20); _canvas.Children.Add(hint);
        MouseLeftButtonDown += (_, e) => { _start = e.GetPosition(_canvas); CaptureMouse(); };
        MouseMove += (_, e) =>
        {
            if (_start is not { } start) return;
            var end = e.GetPosition(_canvas);
            Canvas.SetLeft(_selection, Math.Min(start.X, end.X)); Canvas.SetTop(_selection, Math.Min(start.Y, end.Y));
            _selection.Width = Math.Abs(end.X - start.X); _selection.Height = Math.Abs(end.Y - start.Y);
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (_start is not { } start) return;
            var end = e.GetPosition(_canvas);
            var first = _canvas.PointToScreen(start); var last = _canvas.PointToScreen(end);
            var width = (int)Math.Abs(last.X - first.X); var height = (int)Math.Abs(last.Y - first.Y);
            if (width < 3 || height < 3) { _start = null; ReleaseMouseCapture(); return; }
            SelectedBounds = new((int)Math.Min(first.X, last.X), (int)Math.Min(first.Y, last.Y), width, height);
            ReleaseMouseCapture(); DialogResult = true;
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; } };
    }
}
