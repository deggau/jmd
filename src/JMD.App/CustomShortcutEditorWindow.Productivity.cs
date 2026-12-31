using ComboBox = System.Windows.Controls.ComboBox;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ListBox = System.Windows.Controls.ListBox;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using JMD.Core;
using JMD.Windows;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;

namespace JMD.App;

internal sealed partial class CustomShortcutEditorWindow
{
    private bool _renderingProperties;
    private bool _compact = true;
    private readonly HashSet<string> _selectedSteps = [];
    private readonly List<CustomWorkflowStep> _copiedSteps = [];
    private readonly Dictionary<string, WorkflowStepProgress> _progress = [];
    private readonly ListBox _diagnostics = new() { MaxHeight = 140, MinHeight = 40 };
    private readonly TextBlock _inputsSummary = new() { Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _variableValues = new() { IsReadOnly = true, AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly CheckBox _isComponent = new() { Content = "Salvar como componente reutilizável", Foreground = Brushes.White, Margin = new Thickness(2, 10, 2, 6) };
    private readonly DispatcherTimer _autoApply = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _replaceRecording;
    public HashSet<string> KnownVariableNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsComponent => _isComponent.IsChecked == true;
    public WorkflowExecutionSession? TestExecution { get; private set; }
    public IntPtr InitialWindowHandle { get; set; }
    public IReadOnlyList<WorkflowComponentOption> Components { get; set; } = [];
    public Func<string, List<CustomWorkflowStep>, WorkflowComponentOption>? SaveComponent { get; set; }
    private int NodeStride => _compact ? 76 : 164;
    private int NodeHeight => _compact ? 64 : 126;

    private static CustomWorkflowStep ToModel(StepDraft step) => new()
    {
        Id = step.Id, Action = step.Action, Value = step.Value, VariableName = step.VariableName,
        DisplayText = step.DisplayText, RecordedLiteral = step.RecordedLiteral,
        Label = step.Label, Group = step.Group, Disabled = step.Disabled, Breakpoint = step.Breakpoint,
        WaitForTarget = step.WaitForTarget, RetryCount = step.RetryCount,
        DelayMilliseconds = step.DelayMilliseconds, RepeatCount = step.RepeatCount,
        TimeoutMilliseconds = step.TimeoutMilliseconds, MonitorDeviceName = step.MonitorDeviceName, WindowBounds = step.WindowBounds,
        WindowState = step.WindowState, CapturedMonitorBounds = step.CapturedMonitorBounds, ReadyControl = step.ReadyControl, AllowMonitorFallback = step.AllowMonitorFallback,
        ControlCondition = step.ControlCondition, SkipStepsWhenFalse = step.SkipStepsWhenFalse,
        UseExplicitControlTargets = step.UseExplicitControlTargets, TrueTargetStepId = step.TrueTargetStepId,
        FalseTargetStepId = step.FalseTargetStepId, ExpectedControlValue = step.ExpectedControlValue,
        JumpTargetStepId = step.JumpTargetStepId, MouseAction = step.MouseAction,
        ChromeProfileDirectory = step.ChromeProfileDirectory, InputMappings = step.InputMappings, OutputMappings = step.OutputMappings
    };

    private void InitializeProductivity()
    {
        Loaded += (_, _) => RefreshPalette?.Invoke();
        _autoApply.Tick += (_, _) =>
        {
            _autoApply.Stop();
            if (_renderingProperties || _closed || _testing) return;
            var oldAction = _steps.Count > _selectedIndex ? _steps[_selectedIndex].Action : "";
            SyncSteps(); CommitEdit();
            if (_steps.Count > _selectedIndex && oldAction != _steps[_selectedIndex].Action) RenderSteps();
            else RenderStudioGraph();
        };
        _stepsPanel.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => QueueAutoApply()));
        _stepsPanel.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,
            new SelectionChangedEventHandler((_, _) => QueueAutoApply()));
        _stepsPanel.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => QueueAutoApply()));
        _stepsPanel.AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => QueueAutoApply()));
        Closed += (_, _) => { _autoApply.Stop(); TestExecution?.Stop(); };
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is TextBox || _testing) return;
            if (e.Key == Key.Delete) { DeleteSelection(); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                switch (e.Key)
                {
                    case Key.C: CopySelection(); e.Handled = true; break;
                    case Key.V: PasteSteps(); e.Handled = true; break;
                    case Key.D: CopySelection(); PasteSteps(); e.Handled = true; break;
                    case Key.A: foreach (var step in _steps) _selectedSteps.Add(step.Id); RenderStudioGraph(); e.Handled = true; break;
                    case Key.Z: UndoStep(); e.Handled = true; break;
                    case Key.Y: RedoStep(); e.Handled = true; break;
                }
            }
            else if (e.Key == Key.F5) { _ = TestStudioWorkflowAsync(); e.Handled = true; }
            else if (e.Key == Key.F10) { _ = StartTestAsync(selectedOnly: true); e.Handled = true; }
        };
        _diagnostics.SelectionChanged += (_, _) =>
        {
            if (_diagnostics.SelectedItem is ListBoxItem { Tag: string id } && _steps.FindIndex(step => step.Id == id) is var index && index >= 0)
                SelectStudioStep(index);
        };
    }

    private void QueueAutoApply()
    {
        if (_renderingProperties || _closed) return;
        _autoApply.Stop(); _autoApply.Start();
    }

    private void AddProductivityToolbar(Panel toolbar)
    {
        AddStudioButton(toolbar, "Testar etapa · F10", async () => await StartTestAsync(selectedOnly: true));
        AddStudioButton(toolbar, "Executar daqui", async () => await StartTestAsync(fromSelection: true));
        AddStudioButton(toolbar, "Regravar seleção", () => { if (SelectedIndexes().Count > 0) { _replaceRecording = true; BeginRecording(); } });
        AddStudioButton(toolbar, "Copiar", CopySelection);
        AddStudioButton(toolbar, "Colar", PasteSteps);
        AddStudioButton(toolbar, "Desativar / ativar", ToggleSelection);
        AddStudioButton(toolbar, "Agrupar", GroupSelection);
        AddStudioButton(toolbar, "Criar componente", ExtractComponent);
        var compact = new CheckBox { Content = "Lista compacta", IsChecked = true, Foreground = Brushes.White, Margin = new Thickness(6, 8, 0, 0) };
        compact.Checked += (_, _) => { _compact = true; RenderStudioGraph(); };
        compact.Unchecked += (_, _) => { _compact = false; RenderStudioGraph(); };
        toolbar.Children.Add(compact);
    }

    private void AddExamplePalette(Panel palette, string query, bool examples)
    {
        if (examples)
        {
            foreach (var example in WorkflowEditingPolicy.Examples.Where(example => $"{example.Name} {example.Description}".Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                var button = AddStudioButton(palette, "+ " + example.Name, () => InsertModels(WorkflowEditingPolicy.Duplicate(example.Steps)));
                button.ToolTip = example.Description; button.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left;
                palette.Children.Add(StudioText(example.Description, 10));
            }
        }
        else
        {
            foreach (var component in Components.Where(component => component.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                var button = AddStudioButton(palette, "+ " + component.Name, () => InsertComponent(component));
                button.ToolTip = "Entradas: " + string.Join(", ", component.Inputs); button.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left;
            }
            if (Components.Count == 0) palette.Children.Add(StudioText("Selecione etapas e use Criar componente, ou marque Salvar como componente na aba Workflow.", 11));
        }
    }

    private void InsertComponent(WorkflowComponentOption component)
        => InsertModels([new CustomWorkflowStep { Action = "CallWorkflow", Value = component.Id, Label = component.Name,
            InputMappings = string.Join(Environment.NewLine, component.Inputs.Select(name => $"{name}={{{{{name}}}}}")) }]);

    private List<int> SelectedIndexes()
    {
        var selected = Enumerable.Range(0, _steps.Count).Where(index => _selectedSteps.Contains(_steps[index].Id)).ToList();
        if (selected.Count == 0 && _steps.Count > 0) selected.Add(Math.Clamp(_selectedIndex, 0, _steps.Count - 1));
        return selected;
    }

    private void InsertModels(IEnumerable<CustomWorkflowStep> models)
    {
        SyncSteps(); CommitEdit();
        var drafts = models.Select(ToDraft).ToList();
        if (drafts.Count == 0) return;
        var index = _steps.Count == 0 ? 0 : Math.Min(_selectedIndex + 1, _steps.Count);
        _steps.InsertRange(index, drafts); _selectedIndex = index;
        _selectedSteps.Clear(); foreach (var step in drafts) _selectedSteps.Add(step.Id);
        CommitEdit(); RenderSteps();
    }

    private void CopySelection()
    {
        SyncSteps(); _copiedSteps.Clear();
        _copiedSteps.AddRange(SelectedIndexes().Select(index => ToModel(_steps[index])));
        try { System.Windows.Clipboard.SetData("JMD.WorkflowSteps.v1", JsonSerializer.Serialize(_copiedSteps)); }
        catch (System.Runtime.InteropServices.ExternalException) { }
        StudioStatus($"{_copiedSteps.Count} etapa(s) copiada(s). Use Colar ou Ctrl+V.");
    }
    private void PasteSteps()
    {
        try
        {
            if (System.Windows.Clipboard.GetData("JMD.WorkflowSteps.v1") is string json && json.Length <= 10_000_000 &&
                JsonSerializer.Deserialize<List<CustomWorkflowStep>>(json) is { } clipboardSteps &&
                clipboardSteps.Count <= WorkflowRecordingSession.MaximumSteps && clipboardSteps.Select(step => step.Id).Distinct().Count() == clipboardSteps.Count)
            { InsertModels(WorkflowEditingPolicy.Duplicate(clipboardSteps)); return; }
        }
        catch (Exception exception) when (exception is JsonException or System.Runtime.InteropServices.ExternalException) { }
        InsertModels(WorkflowEditingPolicy.Duplicate(_copiedSteps));
    }
    private void ToggleSelection()
    {
        SyncSteps(); var selected = SelectedIndexes();
        var disabled = selected.Any(index => !_steps[index].Disabled);
        foreach (var index in selected) _steps[index].Disabled = disabled;
        CommitEdit(); RenderSteps();
    }
    private void DeleteSelection()
    {
        SyncSteps(); var ids = SelectedIndexes().Select(index => _steps[index].Id).ToHashSet();
        if (Connections().Any(edge => !ids.Contains(edge.Source) && ids.Contains(edge.Target))) { StudioStatus("Redirecione as conexões que chegam à seleção antes de remover.", true); return; }
        _steps.RemoveAll(step => ids.Contains(step.Id)); _selectedSteps.Clear(); CommitEdit(); RenderSteps();
    }
    private void GroupSelection()
    {
        var name = PromptStudioText("Nome do bloco", "Ex.: Preencher cadastro");
        if (name is null) return;
        SyncSteps(); foreach (var index in SelectedIndexes()) _steps[index].Group = name.Trim();
        CommitEdit(); RenderSteps();
    }
    private void ExtractComponent()
    {
        SyncSteps();
        var selected = SelectedIndexes(); if (selected.Count == 0 || SaveComponent is null) return;
        if (selected[^1] - selected[0] + 1 != selected.Count) { StudioStatus("Selecione um trecho contínuo para criar um componente.", true); return; }
        var ids = selected.Select(index => _steps[index].Id).ToHashSet();
        if (Connections().Any(edge => edge.Target.Length > 0 && ids.Contains(edge.Source) != ids.Contains(edge.Target)))
        { StudioStatus("O trecho tem conexões externas. Inclua o bloco completo antes de extrair.", true); return; }
        var models = WorkflowEditingPolicy.Duplicate(selected.Select(index => ToModel(_steps[index])));
        if (!WorkflowEditingPolicy.TryLoopPairs(models, out _, out var loopError)) { StudioStatus(loopError, true); return; }
        var name = PromptStudioText("Salvar componente reutilizável", "Ex.: Digitar nome e e-mail");
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            var component = SaveComponent(name.Trim(), models);
            Components = Components.Append(component).ToArray();
            _workflowCallOptions = _workflowCallOptions.Append(new(component.Name, component.Id)).ToArray();
            var insertion = selected[0];
            _steps.RemoveAll(step => ids.Contains(step.Id)); _selectedSteps.Clear();
            _steps.Insert(insertion, ToDraft(new CustomWorkflowStep { Action = "CallWorkflow", Value = component.Id, Label = component.Name,
                InputMappings = string.Join(Environment.NewLine, component.Inputs.Select(input => $"{input}={{{{{input}}}}}")),
                OutputMappings = string.Join(Environment.NewLine, models.Where(step => step.Action is "SetVariable" or "ReadControl" or "ReadScreenText" or "PromptVariable" or "ListenVoice")
                    .Select(step => step.VariableName).Distinct(StringComparer.OrdinalIgnoreCase).Select(output => $"{output}={output}")) }));
            _selectedIndex = insertion; CommitEdit(); RenderSteps(); RefreshPalette?.Invoke();
            StudioStatus($"Componente ‘{name}’ salvo na biblioteca. As alterações nele serão usadas por todos os fluxos que o chamam.");
        }
        catch (Exception exception) { StudioStatus("Não foi possível salvar o componente: " + exception.Message, true); }
    }
    private Action? RefreshPalette;

    private string? PromptStudioText(string title, string hint)
    {
        var dialog = new Window { Title = title, Owner = this, Width = 450, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(StudioText(hint)); var input = CreateBox(36); panel.Children.Add(input);
        AddStudioButton(panel, "Confirmar", () => dialog.DialogResult = true, true);
        dialog.Content = panel; dialog.Loaded += (_, _) => input.Focus();
        return dialog.ShowDialog() == true ? input.Text : null;
    }

    private void AddProductivityProperties(Panel body, StepDraft step)
    {
        body.Children.Add(StudioText("IDENTIFICAÇÃO E EXECUÇÃO", 11, true));
        var label = CreateBox(34); label.Text = step.Label; label.ToolTip = "Nome descritivo desta etapa";
        label.TextChanged += (_, _) => step.Label = label.Text; body.Children.Add(StudioText("Nome da etapa", 10)); body.Children.Add(label);
        var group = CreateBox(34); group.Text = step.Group;
        group.TextChanged += (_, _) => step.Group = group.Text; body.Children.Add(StudioText("Bloco", 10)); body.Children.Add(group);
        Check("Etapa desativada", step.Disabled, value => step.Disabled = value);
        Check("Pausar antes desta etapa", step.Breakpoint, value => step.Breakpoint = value);
        if (step.Action is "Focus" or "ClickControl" or "SetControlValue")
            Check("Aguardar o controle ficar disponível", step.WaitForTarget, value => step.WaitForTarget = value);
        var retries = CreateBox(34); retries.Text = step.RetryCount.ToString(CultureInfo.InvariantCulture);
        retries.TextChanged += (_, _) => step.RetryCount = int.TryParse(retries.Text, out var count) ? count : -1;
        body.Children.Add(StudioText("Novas tentativas em caso de falha (0–10). Uma ação já aplicada pode se repetir.", 10)); body.Children.Add(retries);
        if (step.Action is "Focus" or "ClickControl" or "SetControlValue")
        {
            var timeout = CreateBox(34); timeout.Text = step.TimeoutMilliseconds.ToString(CultureInfo.InvariantCulture);
            timeout.TextChanged += (_, _) => step.TimeoutMilliseconds = int.TryParse(timeout.Text, out var milliseconds) ? milliseconds : -1;
            body.Children.Add(StudioText("Tempo limite do alvo (ms)", 10)); body.Children.Add(timeout);
        }
        if (step.Action is "Focus" or "ClickControl" or "SetControlValue" or "WaitControl" or "ReadControl" or "Click")
            AddStudioButton(body, "Conferir alvo na tela", () => CheckTarget(step));
        if (step.Action == "PrepareWindow")
        {
            var state = new ComboBox { ItemsSource = new[] { "Normal", "Maximizada" }, SelectedIndex = step.WindowState == "Maximized" ? 1 : 0, Margin = new Thickness(0, 4, 0, 4) };
            state.SelectionChanged += (_, _) => step.WindowState = state.SelectedIndex == 1 ? "Maximized" : "Normal";
            body.Children.Add(StudioText("Estado da janela", 10)); body.Children.Add(state);
            var ready = CreateBox(34); ready.Text = step.ReadyControl;
            ready.TextChanged += (_, _) => step.ReadyControl = ready.Text;
            body.Children.Add(StudioText("Controle que indica carregamento concluído · id: ou name: (opcional)", 10)); body.Children.Add(ready);
            Check("Usar monitor principal se o monitor gravado estiver ausente", step.AllowMonitorFallback, value => step.AllowMonitorFallback = value);
            AddStudioButton(body, "Capturar configuração atual da janela", () =>
            {
                SyncSteps();
                if (!WorkflowWindowPreparation.TryCapture(FindStudioTarget(step), out var layout) || layout is null)
                { StudioStatus("Não encontrei a janela. Informe o título ou processo.", true); return; }
                step.WindowBounds = layout.Bounds; step.MonitorDeviceName = layout.MonitorDeviceName;
                step.CapturedMonitorBounds = layout.MonitorBounds; step.WindowState = layout.State;
                CommitEdit(); RenderSteps();
            });
        }
        if (step.Action == "Shortcut") AddStudioButton(body, "Capturar combinação de teclas…", () =>
        {
            var dialog = new Window { Title = "Pressione o atalho", Owner = this, Width = 400, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background };
            var panel = new StackPanel { Margin = new Thickness(18) }; panel.Children.Add(StudioText("Pressione a combinação, incluindo Ctrl, Alt, Shift ou Win."));
            var input = CreateBox(38); input.PreviewKeyDown += CaptureShortcut; panel.Children.Add(input);
            AddStudioButton(panel, "Usar atalho", () =>
            {
                if (ShortcutParser.TryParse(input.Text, out _, out _)) dialog.DialogResult = true;
            }, true);
            dialog.Content = panel; dialog.Loaded += (_, _) => input.Focus();
            if (dialog.ShowDialog() == true && step.ValueBox is not null) step.ValueBox.Text = input.Text;
        });
        if (step.Action is "ClickImage" or "WaitImage")
        {
            AddStudioButton(body, "Escolher imagem…", () =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Imagens|*.png;*.bmp;*.jpg;*.jpeg", Title = "Imagem de referência" };
                if (picker.ShowDialog(this) == true && step.ValueBox is not null) step.ValueBox.Text = picker.FileName;
            });
            AddStudioButton(body, "Capturar imagem na tela…", async () => await CaptureVisualRegionAsync(step, image: true));
        }
        if (step.Action == "ReadScreenText")
            AddStudioButton(body, "Selecionar região de OCR…", async () => await CaptureVisualRegionAsync(step, image: false));
        if (_progress.TryGetValue(step.Id, out var progress)) body.Children.Add(StudioText($"{progress.Message} · {progress.ElapsedMilliseconds} ms", 11));
        void Check(string text, bool initial, Action<bool> changed)
        {
            var check = new CheckBox { Content = text, IsChecked = initial, Foreground = Brushes.White, Margin = new Thickness(0, 7, 0, 0) };
            check.Checked += (_, _) => changed(true); check.Unchecked += (_, _) => changed(false); body.Children.Add(check);
        }
    }

    private UIElement BuildWindowBoundsEditor(StepDraft step, TextBox serialized)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var grid = new Grid(); for (var i = 0; i < 4; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        var values = step.WindowBounds.Split(','); var boxes = new TextBox[4]; var labels = new[] { "X", "Y", "Largura", "Altura" };
        for (var i = 0; i < 4; i++)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 4, 0) }; cell.Children.Add(StudioText(labels[i], 10));
            boxes[i] = CreateBox(34); boxes[i].Text = values.Length == 4 ? values[i] : ""; cell.Children.Add(boxes[i]);
            Grid.SetColumn(cell, i); grid.Children.Add(cell);
            boxes[i].TextChanged += (_, _) => serialized.Text = string.Join(",", boxes.Select(box => box?.Text ?? ""));
        }
        panel.Children.Add(StudioText("Posição e tamanho em pixels da tela", 10)); panel.Children.Add(grid);
        AddStudioButton(panel, "Capturar medidas da janela", () =>
        {
            SyncSteps(); var target = FindStudioTarget(step);
            if (target == IntPtr.Zero || !WorkflowWindowAutomation.TryGetBounds(target, out var bounds)) { StudioStatus("Escolha a janela em uma etapa Aguardar janela antes de capturar as medidas.", true); return; }
            var current = new[] { bounds.X, bounds.Y, bounds.Width, bounds.Height };
            for (var i = 0; i < boxes.Length; i++) boxes[i].Text = current[i].ToString(CultureInfo.InvariantCulture);
        });
        return panel;
    }

    private async Task CaptureVisualRegionAsync(StepDraft step, bool image)
    {
        SyncSteps(); Hide(); DesktopModeChanged?.Invoke(true);
        try
        {
            var region = new WorkflowRegionCapture();
            if (region.ShowDialog() != true || region.SelectedBounds is not { } bounds) return;
            await Task.Delay(150);
            if (image)
            {
                var directory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JMD", "workflow-images");
                System.IO.Directory.CreateDirectory(directory);
                var path = System.IO.Path.Combine(directory, Guid.NewGuid().ToString("N") + ".png");
                using var screenshot = WorkflowVisualAutomation.Capture(bounds);
                screenshot.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                step.Value = path;
            }
            else step.WindowBounds = $"{bounds.X},{bounds.Y},{bounds.Width},{bounds.Height}";
            CommitEdit(); RenderSteps();
        }
        catch (Exception exception) { StudioStatus("Falha ao capturar a região: " + exception.Message, true); }
        finally { DesktopModeChanged?.Invoke(false); if (!_closed) { Show(); Activate(); } }
    }

    private IntPtr FindStudioTarget(StepDraft step)
    {
        if (step.Action is "PrepareWindow" or "PositionWindow" or "ResizeWindow" or "MaximizeWindow" && !string.IsNullOrWhiteSpace(step.Value))
        {
            var parsed = WorkflowWindowTargetPolicy.Parse(step.Value);
            return WorkflowWindowAutomation.FindWindow(parsed.IsProcess, parsed.Value)?.Handle ?? IntPtr.Zero;
        }
        var index = _steps.IndexOf(step);
        var previous = _steps.Take(index + 1).LastOrDefault(candidate => candidate.Action is "WaitWindow" or "PrepareWindow" && !candidate.Disabled && !string.IsNullOrWhiteSpace(candidate.Value));
        if (previous is not null)
        {
            var parsed = WorkflowWindowTargetPolicy.Parse(previous.Value);
            return WorkflowWindowAutomation.FindWindow(parsed.IsProcess, parsed.Value)?.Handle ?? IntPtr.Zero;
        }
        return InitialWindowHandle;
    }

    private void CheckTarget(StepDraft step)
    {
        SyncSteps(); var handle = FindStudioTarget(step);
        if (handle == IntPtr.Zero) { StudioStatus("Não encontrei a janela. Configure uma etapa Aguardar janela antes da interação.", true); return; }
        try
        {
            var bounds = WorkflowTargetPreview.Bounds(handle, ToModel(step));
            if (bounds is null) { StudioStatus("O alvo não foi encontrado ou não é único. Use Escolher campo no aplicativo.", true); return; }
            WorkflowWindowAutomation.Activate(handle);
            WorkflowTargetPreview.Show(bounds.Value);
            StudioStatus(step.Action == "Click" ? "Posição destacada. Este clique depende do layout da janela." : "Controle encontrado e destacado.");
        }
        catch (Exception exception) { StudioStatus("Não foi possível conferir o alvo: " + exception.Message, true); }
    }

    private async Task StartTestAsync(bool selectedOnly = false, bool fromSelection = false)
    {
        if (_testing || _steps.Count == 0) return;
        SyncSteps(); CommitEdit();
        using var session = new WorkflowExecutionSession { StartIndex = selectedOnly || fromSelection ? _selectedIndex : 0,
            EndIndex = selectedOnly ? _selectedIndex + 1 : null, WindowHandle = FindStudioTarget(_steps[selectedOnly || fromSelection ? Math.Clamp(_selectedIndex, 0, _steps.Count - 1) : 0]) };
        if (selectedOnly && _steps[_selectedIndex].Action is "Repeat" or "ForEach" or "EndLoop")
        { StudioStatus("Para testar repetições, use Executar daqui ou Testar workflow.", true); return; }
        if (fromSelection && WorkflowEditingPolicy.TryLoopPairs(_steps.Select(ToModel).ToArray(), out var pairs, out _) &&
            pairs.Any(pair => pair.Key < _selectedIndex && pair.Value > _selectedIndex))
        { StudioStatus("Selecione o início da repetição para executar o bloco com seu contexto.", true); return; }
        TestExecution = session;
        try
        {
            if (!CollectTestInputs(session)) return;
            var error = _validate?.Invoke(this); if (error is not null) { StudioStatus(error, true); return; }
            if (_testWorkflow is null) return;
            _progress.Clear(); _diagnostics.Items.Clear();
            session.Progress += OnProgress;
            _testing = true; RecordingStateChanged?.Invoke(true); DesktopModeChanged?.Invoke(true); Hide();
            var overlay = new WorkflowExecutionOverlay(session); overlay.Show();
            try
            {
                if (session.WindowHandle != IntPtr.Zero) WorkflowWindowAutomation.Activate(session.WindowHandle);
                await Task.Delay(150);
                var succeeded = await _testWorkflow(this);
                StudioStatus(succeeded ? "Teste concluído. Resultados disponíveis nas etapas." : "Execução interrompida. Selecione o diagnóstico para corrigir a etapa.", !succeeded);
            }
            finally { overlay.Close(); }
        }
        catch (Exception exception) { StudioStatus("Teste interrompido: " + exception.Message, true); }
        finally
        {
            session.Progress -= OnProgress; TestExecution = null; _testing = false;
            RecordingStateChanged?.Invoke(false);
            DesktopModeChanged?.Invoke(false);
            if (!_closed) { Show(); Activate(); RenderSteps(); }
        }
    }

    private bool CollectTestInputs(WorkflowExecutionSession session)
    {
        var scope = _steps.Skip(session.StartIndex).Take((session.EndIndex ?? _steps.Count) - session.StartIndex).Select(ToModel).ToArray();
        var names = WorkflowEditingPolicy.Inputs(scope).Where(name => !KnownVariableNames.Contains(name)).ToArray();
        if (names.Length == 0) return true;
        var dialog = new Window { Title = "Entradas para este teste", Owner = this, Width = 460, MaxHeight = 650,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background };
        var body = new StackPanel { Margin = new Thickness(18) };
        body.Children.Add(StudioText("Preencha as entradas apenas para esta execução. Nenhum valor será salvo no workflow.", 11));
        var inputs = names.ToDictionary(name => name, _ => CreateBox(72, multiline: true));
        foreach (var pair in inputs) { body.Children.Add(StudioText(pair.Key, 11)); body.Children.Add(pair.Value); }
        AddStudioButton(body, "Executar", () => dialog.DialogResult = true, true);
        dialog.Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (dialog.ShowDialog() != true) return false;
        foreach (var pair in inputs) session.Variables[pair.Key] = pair.Value.Text;
        return true;
    }

    private void OnProgress(WorkflowStepProgress progress)
    {
        _progress[progress.StepId] = progress;
        _variableValues.Text = string.Join(Environment.NewLine, progress.Variables.Select(pair => $"{pair.Key} = {pair.Value}"));
        if (progress.State is "failed" or "retrying" or "succeeded" or "stopped")
        {
            _diagnostics.Items.Add(new ListBoxItem { Tag = progress.StepId, Content = $"{progress.Index + 1:00} · {progress.Message} · {progress.ElapsedMilliseconds} ms",
                Foreground = progress.State == "failed" ? Brushes.OrangeRed : Brushes.LightGray });
            if (progress.State == "failed") _selectedIndex = Math.Max(0, _steps.FindIndex(step => step.Id == progress.StepId));
        }
        RenderStudioGraph();
    }
}
