using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using TextBox = System.Windows.Controls.TextBox;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using JMD.Core;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;

namespace JMD.App;

internal sealed class WorkflowExecutionOverlay : Window
{
    private readonly WorkflowExecutionSession _session;
    private readonly TextBlock _status = new() { Text = "Preparando execução…", Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
    private readonly Button _pause, _continue, _next;
    private readonly TextBox _variables = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 140,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0) };

    public WorkflowExecutionOverlay(WorkflowExecutionSession session)
    {
        _session = session;
        Title = "JMD · Execução do workflow";
        Width = 420; SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.ToolWindow; ResizeMode = ResizeMode.NoResize;
        ShowActivated = false; ShowInTaskbar = false; Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(30, 33, 41));
        Left = SystemParameters.WorkArea.Right - Width - 18; Top = SystemParameters.WorkArea.Top + 24;
        var body = new StackPanel { Margin = new Thickness(12) };
        body.Children.Add(_status);
        var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        _pause = Add("Pausar", session.Pause);
        _continue = Add("Continuar", () => session.Continue());
        _next = Add("Próxima etapa", () => session.Continue(oneStep: true));
        _continue.IsEnabled = _next.IsEnabled = false;
        Add("Parar", session.Stop);
        body.Children.Add(controls); body.Children.Add(_variables); Content = body;
        session.Progress += Update;
        Closed += (_, _) => { session.Progress -= Update; session.Stop(); };
        // Buttons return focus to the target before input automation resumes.
        Button Add(string label, Action action)
        {
            var button = new Button { Content = label, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 5, 0) };
            button.Click += (_, _) => { action(); if (session.WindowHandle != IntPtr.Zero) JMD.Windows.WorkflowWindowAutomation.Activate(session.WindowHandle); };
            controls.Children.Add(button);
            return button;
        }
    }

    private void Update(WorkflowStepProgress progress)
    {
        _status.Text = $"Etapa {progress.Index + 1} · {progress.Message}";
        _variables.Text = string.Join(Environment.NewLine, progress.Variables.Select(pair => $"{pair.Key} = {pair.Value}"));
        _pause.IsEnabled = !_session.IsPaused;
        _continue.IsEnabled = _next.IsEnabled = _session.IsPaused;
    }
}
