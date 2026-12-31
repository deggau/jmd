using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using JMD.Core;
using JMD.Windows;
using Border = System.Windows.Controls.Border;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;
using Size = System.Drawing.Size;

namespace JMD.App;

internal sealed record ToolboxCommandOption(string Id, string Name, string Description, string? IconDataUrl, bool Enabled);

internal sealed class ApplicationToolboxWindow : Window
{
    private readonly WrapPanel _buttons = new() { Margin = new Thickness(4) };
    private readonly ScrollViewer _viewport;
    private System.Drawing.Point _dragStart;
    private Rectangle _dragBounds;
    private readonly Border _surface;
    private bool _resizing;
    private double _resizeScale, _maximumWidth = 650, _maximumHeight = 500;
    public double ButtonScale { get; private set; } = 1;
    private Brush _foreground = Brushes.White;
    public bool IsDragging { get; private set; }
    public IntPtr Handle => new WindowInteropHelper(this).Handle;
    public event Action<string>? CommandClicked;
    public event Action? ConfigureRequested;
    public event Action? DragCompleted;

    public ApplicationToolboxWindow()
    {
        Title = "JMD · Toolbox do aplicativo";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent;
        ShowActivated = false; ShowInTaskbar = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = false;
        _viewport = new ScrollViewer { Content = _buttons, Focusable = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
        grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
        Grid.SetRow(_viewport, 1); Grid.SetColumn(_viewport, 1); grid.Children.Add(_viewport);
        Grip(0, 0, 3, 1); Grip(0, 2, 3, 1); Grip(0, 1, 1, 1); Grip(2, 1, 1, 1);
        _surface = new Border { CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(245, 29, 33, 41)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(75, 86, 101)), BorderThickness = new Thickness(1), Child = grid };
        Content = _surface;
        SourceInitialized += (_, _) =>
        {
            var handle = Handle;
            SetWindowLongPtr(handle, -20, new IntPtr(GetWindowLongPtr(handle, -20).ToInt64() | 0x08000000L | 0x80L));
            HwndSource.FromHwnd(handle)?.AddHook((IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (message == 0x0021) { handled = true; return new IntPtr(3); }
                return IntPtr.Zero;
            });
        };
        LostMouseCapture += (_, _) => FinishDrag();
        MouseMove += (_, e) =>
        {
            if (!IsDragging || e.LeftButton != MouseButtonState.Pressed || !GetPhysicalCursorPos(out var cursor)) return;
            if (_resizing)
            {
                var change = ((cursor.X - _dragStart.X) + (cursor.Y - _dragStart.Y)) / (double)Math.Max(1, _dragBounds.Width + _dragBounds.Height);
                SetScale(_resizeScale * (1 + change));
                UpdateLayout();
            }
            else WorkflowWindowAutomation.MoveAndResize(Handle, new Rectangle(_dragBounds.X + cursor.X - _dragStart.X,
                _dragBounds.Y + cursor.Y - _dragStart.Y, _dragBounds.Width, _dragBounds.Height));
        };
        MouseLeftButtonUp += (_, _) => { if (IsDragging) { FinishDrag(); ReleaseMouseCapture(); } };

        var resize = new Border { Background = new SolidColorBrush(Color.FromRgb(130, 149, 174)), CornerRadius = new CornerRadius(2),
            Width = 12, Height = 12, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = System.Windows.Input.Cursors.SizeNWSE, ToolTip = "Arraste para redimensionar o toolbox e seus botões" };
        Grid.SetColumn(resize, 1); Grid.SetColumnSpan(resize, 2); Grid.SetRow(resize, 1); Grid.SetRowSpan(resize, 2); grid.Children.Add(resize);
        resize.MouseLeftButtonDown += (_, e) =>
        {
            if (!GetPhysicalCursorPos(out _dragStart) || !WorkflowWindowAutomation.TryGetBounds(Handle, out _dragBounds)) return;
            _resizing = true; _resizeScale = ButtonScale; IsDragging = true; CaptureMouse(); e.Handled = true;
        };

        void Grip(int column, int row, int columnSpan, int rowSpan)
        {
            var grip = new Border { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.SizeAll,
                ToolTip = "Arraste esta borda para posicionar o toolbox na janela" };
            Grid.SetColumn(grip, column); Grid.SetRow(grip, row); Grid.SetColumnSpan(grip, columnSpan); Grid.SetRowSpan(grip, rowSpan); grid.Children.Add(grip);
            grip.MouseLeftButtonDown += (_, e) =>
            {
                if (!GetPhysicalCursorPos(out _dragStart) || !WorkflowWindowAutomation.TryGetBounds(Handle, out _dragBounds)) return;
                IsDragging = true; CaptureMouse(); e.Handled = true;
            };
        }
    }

    public void Render(ApplicationToolboxProfile profile, IReadOnlyList<ToolboxCommandOption> commands)
    {
        _buttons.Children.Clear();
        _maximumWidth = profile.MaximumWidth; _maximumHeight = profile.MaximumHeight;
        _surface.Background = ApplicationToolboxTheme.Background(profile.BackgroundColor);
        _foreground = ApplicationToolboxTheme.Foreground(profile.BackgroundColor);
        _buttons.Orientation = profile.Vertical ? Orientation.Vertical : Orientation.Horizontal;
        SetScale(profile.ButtonScale);
        Add("settings", "Configurar toolbox de " + profile.ApplicationName, "", true, null, () => ConfigureRequested?.Invoke(), false);
        foreach (var entry in profile.Buttons)
        {
            var command = commands.FirstOrDefault(command => command.Id == entry.CommandId);
            var label = entry.Label.Length > 0 ? entry.Label : command?.Name ?? "Comando indisponível";
            Add(entry.CommandId, label, command?.Description ?? "Este comando foi removido. Altere a configuração do toolbox.",
                command?.Enabled == true, command?.IconDataUrl, () => CommandClicked?.Invoke(entry.CommandId), profile.ShowLabels);
        }
        Title = "JMD · Toolbox de " + profile.ApplicationName;
    }

    private void Add(string id, string name, string description, bool enabled, string? image, Action clicked, bool showLabel)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new Image { Source = CommandIconService.Image(id, image), Width = 32, Height = 32 });
        if (showLabel) content.Children.Add(new TextBlock { Text = name, MaxWidth = 125, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Foreground = _foreground, Margin = new Thickness(6, 0, 3, 0) });
        var button = new Button { Content = content, Padding = new Thickness(5), Margin = new Thickness(2),
            Style = ApplicationToolboxTheme.OverlayButton(_foreground), BorderThickness = new Thickness(0), Focusable = false, IsEnabled = enabled,
            ToolTip = name + (description.Length > 0 ? "\n" + description : "") + (!enabled ? "\nComando indisponível para este aplicativo." : "") };
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => clicked(); _buttons.Children.Add(button);
    }

    public Size ConstrainAndMeasure(Rectangle target)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        _availableHeight = Math.Max(48, Math.Min(_maximumHeight, target.Height / dpi.DpiScaleY - 32));
        _availableWidth = Math.Max(48, Math.Min(_maximumWidth, target.Width / dpi.DpiScaleX - 32));
        SetScale(ButtonScale);
        UpdateLayout();
        return new Size(Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY)));
    }

    private double _availableHeight = 500, _availableWidth = 650;
    private void SetScale(double scale)
    {
        ButtonScale = ApplicationToolboxPolicy.NormalizeScale(scale);
        if (_buttons.LayoutTransform is not ScaleTransform transform || transform.ScaleX != ButtonScale || transform.ScaleY != ButtonScale)
            _buttons.LayoutTransform = new ScaleTransform(ButtonScale, ButtonScale);
        _viewport.MaxWidth = _availableWidth; _viewport.MaxHeight = _availableHeight;
        // Wrap along the main axis and scroll across the extra rows/columns when necessary.
        _buttons.MaxHeight = _buttons.Orientation == Orientation.Vertical ? Math.Max(48, _availableHeight - 20) / ButtonScale : double.PositiveInfinity;
        _buttons.MaxWidth = _buttons.Orientation == Orientation.Horizontal ? Math.Max(48, _availableWidth - 20) / ButtonScale : double.PositiveInfinity;
    }
    private void FinishDrag() { if (!IsDragging) return; IsDragging = false; _resizing = false; DragCompleted?.Invoke(); }

    [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out System.Drawing.Point point);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr handle, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr handle, int index, IntPtr value);
}
