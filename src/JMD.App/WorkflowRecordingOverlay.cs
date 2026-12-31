using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using JMD.Core;
using JMD.Windows;
using Panel = System.Windows.Controls.Panel;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using CheckBox = System.Windows.Controls.CheckBox;
using Orientation = System.Windows.Controls.Orientation;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;

namespace JMD.App;

internal sealed class WorkflowRecordingOverlay : Window
{
    private readonly WorkflowRecordingSession _session = new();
    private readonly WorkflowInteractionRecorder _recorder = new();
    private readonly TextBlock _state = new() { Foreground = Brushes.OrangeRed, FontWeight = FontWeights.SemiBold, FontSize = 15 };
    private readonly TextBlock _count = new() { Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _last = new() { Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap, MaxHeight = 64, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _notice = new() { Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _pause;
    private readonly Button _save;
    private string _lastTarget = "";
    private bool _closed;
    private bool _saving;
    private bool _started;
    private ControlInspectorWindow? _inspector;
    public IReadOnlyList<WorkflowRecordedStep>? SavedSteps { get; private set; }

    public WorkflowRecordingOverlay()
    {
        Title = "Workflow Studio · Gravação";
        Width = 390; SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        Background = (Brush)System.Windows.Application.Current.FindResource("SurfaceBrush");
        var body = new StackPanel();
        Content = new Border { Background = Background, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16), Child = body };
        var title = new TextBlock { Text = "WORKFLOW STUDIO  /  GRAVAÇÃO", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        WindowDragBehavior.Attach(this, title);
        body.Children.Add(title);
        body.Children.Add(_state); body.Children.Add(_count); body.Children.Add(_last);
        var actions = new WrapPanel { Margin = new Thickness(0, 14, 0, 8) };
        _pause = AddButton(actions, "Pausar", () => SetPaused(!_session.IsPaused));
        _save = AddButton(actions, "Salvar · Revisar", async () => await SaveRecordingAsync(), primary: true);
        _save.IsEnabled = false;
        AddButton(actions, "Descartar", Close);
        body.Children.Add(actions);
        var prepareWindows = new CheckBox { Content = "Registrar posição, tamanho e monitor ao trocar de janela", IsChecked = true,
            Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 8),
            ToolTip = "Adiciona uma etapa Preparar janela ao abrir ou focar outro aplicativo. A reprodução também aguarda a janela responder." };
        prepareWindows.Checked += (_, _) => _recorder.CaptureWindowLayout = true;
        prepareWindows.Unchecked += (_, _) => _recorder.CaptureWindowLayout = false;
        body.Children.Add(prepareWindows);
        var windowTools = new WrapPanel();
        AddButton(windowTools, "Capturar janela atual", CaptureCurrentWindow);
        body.Children.Add(windowTools);
        body.Children.Add(new Separator { Margin = new Thickness(0, 4, 0, 8) });
        body.Children.Add(new TextBlock { Text = "Adicionar à gravação", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold });
        var tools = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        AddButton(tools, "Abrir arquivo…", ChooseFile);
        AddButton(tools, "Texto…", () => PromptStep("Texto para digitar", "Type"));
        AddButton(tools, "Atalho…", () => PromptStep("Atalho de teclado, por exemplo Ctrl+L", "Shortcut"));
        AddButton(tools, "Campo / clique…", InspectTarget);
        AddButton(tools, "Pausa 1 s", () => AddManual(new("Wait", "1000")));
        body.Children.Add(tools); body.Children.Add(_notice);
        _notice.Text = "Use os outros aplicativos normalmente. Cliques, campos, teclas e mudanças de janela viram etapas. Use Pausar para interações que não fazem parte do fluxo.";
        _recorder.Interaction += interaction => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closed || interaction.Generation != _recorder.Generation) return;
            _lastTarget = interaction.WindowTarget;
            try { if (_session.Add(interaction)) Refresh(); }
            catch (InvalidOperationException exception) { SetPaused(true); _notice.Text = exception.Message; }
        }));
        _recorder.Notice += text => Dispatcher.BeginInvoke(new Action(() => { if (!_closed) { if (_recorder.IsPaused) SetPaused(true); _notice.Text = text; } }));
        Loaded += (_, _) =>
        {
            if (_started) return;
            _started = true;
            Left = SystemParameters.WorkArea.Right - ActualWidth - 18;
            Top = SystemParameters.WorkArea.Top + 24;
            try { _recorder.Start(); Refresh(); }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
            { SetPaused(true); _pause.IsEnabled = false; _notice.Text = $"Não foi possível iniciar a gravação: {exception.Message}"; }
        };
        Closed += (_, _) => { _closed = true; _inspector?.Close(); _recorder.Dispose(); };
    }

    private async Task SaveRecordingAsync()
    {
        if (_saving || _closed) return;
        _saving = true;
        _save.IsEnabled = false; _pause.IsEnabled = false;
        _notice.Text = "Finalizando as últimas interações…";
        try
        {
            await _recorder.FinishAsync();
            if (_closed) return;
            SavedSteps = _session.Steps;
            Close();
        }
        catch (TimeoutException)
        {
            _saving = false;
            _state.Text = "Aguardando o aplicativo";
            _notice.Text = "Uma consulta ao aplicativo está demorando. Clique em Salvar novamente para aguardar sua conclusão ou descarte a gravação.";
            _save.IsEnabled = true;
        }
    }

    private void SetPaused(bool paused)
    {
        _recorder.SetPaused(paused); _session.SetPaused(paused); Refresh();
    }

    private void Refresh()
    {
        _state.Text = _session.IsPaused ? "Ⅱ  Pausado" : "●  Gravando…";
        _state.Foreground = _session.IsPaused ? Brushes.Gold : Brushes.OrangeRed;
        _pause.Content = _session.IsPaused ? "Continuar" : "Pausar";
        _count.Text = $"{_session.Steps.Count} etapa(s) capturada(s)";
        _save.IsEnabled = !_saving && _session.Steps.Count > 0;
        var step = _session.Steps.LastOrDefault();
        _last.Text = step is null ? "Aguardando sua primeira interação…" : $"{WorkflowStudioPolicy.Label(step.Action)} · {(step.Action == "SetControlValue" ? step.Value : step.Value.Replace('\n', ' '))}";
    }

    private void AddManual(WorkflowRecordedStep step)
    {
        var paused = _session.IsPaused;
        _session.SetPaused(false);
        try { _session.Add(new(_lastTarget, step)); }
        catch (InvalidOperationException exception) { _notice.Text = exception.Message; }
        finally { _session.SetPaused(paused); }
        Refresh();
    }

    private void CaptureCurrentWindow()
    {
        if (!_recorder.TryCaptureWindowPreparation(out var interaction) || interaction is null)
        { _notice.Text = "Ative a janela do aplicativo e depois clique em Capturar janela atual."; return; }
        var paused = _session.IsPaused;
        _session.SetPaused(false);
        try
        {
            _session.Add(interaction);
            _notice.Text = $"Janela registrada: {interaction.Step.WindowBounds} · {interaction.Step.MonitorDeviceName} · {(interaction.Step.WindowState == "Maximized" ? "maximizada" : "normal")}.";
        }
        catch (InvalidOperationException exception) { _notice.Text = exception.Message; }
        finally { _session.SetPaused(paused); }
        Refresh();
    }

    private void ChooseFile()
    {
        var paused = _session.IsPaused; SetPaused(true);
        try
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Arquivo ou programa do workflow" };
            if (picker.ShowDialog(this) != true) return;
            AddManual(new("OpenProgram", $"\"{picker.FileName}\""));
            Process.Start(new ProcessStartInfo(picker.FileName) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        { _notice.Text = $"O arquivo foi adicionado. Não foi possível abri-lo: {exception.Message}"; }
        finally { SetPaused(paused); }
    }

    private void PromptStep(string title, string action)
    {
        var paused = _session.IsPaused; SetPaused(true);
        try
        {
            var dialog = new Window { Title = title, Owner = this, Width = 450, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Background, Topmost = true, ResizeMode = ResizeMode.NoResize };
            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            var input = new TextBox { Height = action == "Type" ? 100 : 38, AcceptsReturn = action == "Type", TextWrapping = TextWrapping.Wrap, Padding = new Thickness(8) };
            panel.Children.Add(input);
            var error = new TextBlock { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(error);
            var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            AddButton(buttons, "Adicionar", () =>
            {
                if (input.Text.Length == 0 || action == "Shortcut" && !ShortcutParser.TryParse(input.Text, out _, out _)) { error.Text = "Informe um valor válido."; return; }
                AddManual(new(action, input.Text)); dialog.DialogResult = true;
            }, primary: true);
            AddButton(buttons, "Cancelar", () => dialog.DialogResult = false);
            panel.Children.Add(buttons); dialog.Content = panel;
            dialog.Loaded += (_, _) => input.Focus(); dialog.ShowDialog();
        }
        finally { SetPaused(paused); }
    }

    private void InspectTarget()
    {
        var paused = _session.IsPaused; SetPaused(true);
        _inspector = new ControlInspectorWindow((value, position) => AddManual(new(position ? "Click" : "Focus", value)));
        _inspector.Closed += (_, _) => { _inspector = null; if (!_closed) { Show(); SetPaused(paused); } };
        Hide(); _inspector.Show();
    }

    private static Button AddButton(Panel panel, string label, Action action, bool primary = false)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 7, 10, 7),
            Style = (Style)System.Windows.Application.Current.FindResource(primary ? "JeyPrimaryButtonStyle" : "JeySecondaryButtonStyle") };
        button.Click += (_, _) => action(); panel.Children.Add(button); return button;
    }
}
