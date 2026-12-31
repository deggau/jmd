using ComboBox = System.Windows.Controls.ComboBox;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using JMD.Core;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using Panel = System.Windows.Controls.Panel;
using Orientation = System.Windows.Controls.Orientation;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using DragDropEffects = System.Windows.DragDropEffects;
using DataObject = System.Windows.DataObject;
using TabControl = System.Windows.Controls.TabControl;

namespace JMD.App;

internal sealed partial class CustomShortcutEditorWindow
{
    private readonly Canvas _studioCanvas = new() { Background = new SolidColorBrush(Color.FromRgb(20, 22, 28)) };
    private readonly ScaleTransform _zoom = new(1, 1);
    private int _selectedIndex;
    private string _connectingFrom = "";
    private string _connectingRoute = "";
    private string _historySnapshot = "";
    private readonly Stack<string> _undo = new();
    private readonly Stack<string> _redo = new();
    private Button? _undoButton, _redoButton;
    private readonly TextBlock _studioCount = new() { Foreground = Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center };
    private WorkflowRecordingOverlay? _recordingOverlay;
    private TabControl? _propertiesTabs;
    private bool _testing;
    public bool RecordOnOpen { get; set; }
    public event Action<bool>? RecordingStateChanged;
    public event Action<bool>? DesktopModeChanged;

    private UIElement BuildStudioContent(IEnumerable<string>? variableNames)
    {
        var layout = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        AddStudioButton(toolbar, "● Gravar interações", BeginRecording, primary: true);
        AddStudioButton(toolbar, "▶ Testar workflow", async () => await TestStudioWorkflowAsync());
        AddStudioButton(toolbar, "Inspecionar controle", () => OpenControlInspector());
        _undoButton = AddStudioButton(toolbar, "↶ Desfazer etapa", UndoStep);
        _redoButton = AddStudioButton(toolbar, "↷ Refazer etapa", RedoStep);
        AddProductivityToolbar(toolbar);
        DockPanel.SetDock(toolbar, Dock.Top); layout.Children.Add(toolbar);

        var diagnostics = new DockPanel();
        diagnostics.Children.Add(StudioText("RESULTADOS · selecione uma linha para abrir a etapa", 10, true));
        DockPanel.SetDock(diagnostics.Children[0], Dock.Top);
        diagnostics.Children.Add(_diagnostics);
        DockPanel.SetDock(diagnostics, Dock.Bottom); layout.Children.Add(diagnostics);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360), MinWidth = 310 });
        var library = new DockPanel { Margin = new Thickness(0, 0, 10, 0) };
        var libraryHeading = new StackPanel();
        var section = new ComboBox { ItemsSource = new[] { "Ações", "Exemplos comuns", "Componentes" }, SelectedIndex = 0,
            Padding = new Thickness(6), Margin = new Thickness(0, 6, 0, 0) };
        libraryHeading.Children.Add(StudioText("BIBLIOTECA DE AÇÕES", 12, true));
        var filter = CreateBox(36); filter.Margin = new Thickness(0, 10, 0, 10);
        filter.ToolTip = "Pesquisar ações por nome ou categoria";
        System.Windows.Automation.AutomationProperties.SetName(filter, "Pesquisar ações");
        libraryHeading.Children.Add(section);
        libraryHeading.Children.Add(filter);
        DockPanel.SetDock(libraryHeading, Dock.Top); library.Children.Add(libraryHeading);
        var palette = new StackPanel();
        library.Children.Add(new ScrollViewer { Content = palette, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        void RenderPalette()
        {
            palette.Children.Clear();
            var query = filter.Text.Trim();
            if (section.SelectedIndex != 0)
            {
                AddExamplePalette(palette, query, examples: section.SelectedIndex == 1);
                return;
            }
            var groups = WorkflowStudioPolicy.Actions.Where(action => $"{action.Name} {action.Category} {action.Hint}".Contains(query, StringComparison.OrdinalIgnoreCase)).GroupBy(action => action.Category);
            foreach (var group in groups)
            {
                var groupLabel = StudioText(group.Key, 11, true); groupLabel.Margin = new Thickness(2, 14, 0, 7); palette.Children.Add(groupLabel);
                foreach (var action in group)
                {
                    var button = AddStudioButton(palette, "+  " + action.Name, () => AddStudioStep(action.Action));
                    button.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left;
                    button.ToolTip = action.Hint;
                }
            }
        }
        RefreshPalette = RenderPalette;
        section.SelectionChanged += (_, _) => RenderPalette();
        filter.TextChanged += (_, _) => RenderPalette(); RenderPalette();
        grid.Children.Add(library);

        var graph = new DockPanel { Margin = new Thickness(0, 0, 10, 0) };
        var graphToolbar = new DockPanel { Margin = new Thickness(10, 0, 10, 10) };
        var zoom = new Slider { Minimum = .5, Maximum = 1.3, Value = 1, Width = 100, ToolTip = "Zoom do diagrama" };
        zoom.ValueChanged += (_, _) => { _zoom.ScaleX = zoom.Value; _zoom.ScaleY = zoom.Value; };
        DockPanel.SetDock(zoom, Dock.Right); graphToolbar.Children.Add(zoom); graphToolbar.Children.Add(_studioCount);
        DockPanel.SetDock(graphToolbar, Dock.Top); graph.Children.Add(graphToolbar);
        _studioCanvas.LayoutTransform = _zoom;
        graph.Children.Add(new ScrollViewer { Content = _studioCanvas, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetColumn(graph, 1); grid.Children.Add(graph);

        var properties = new TabControl { Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), BorderBrush = Brushes.DimGray };
        _propertiesTabs = properties;
        var stepForm = new DockPanel { Margin = new Thickness(10) };
        stepForm.Children.Add(new ScrollViewer { Content = _stepsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        properties.Items.Add(new TabItem { Header = "Etapa selecionada", Content = stepForm });
        var metadata = new StackPanel { Margin = new Thickness(12) };
        AddField(metadata, "Nome do workflow", _name, "Nome exibido nos comandos do JMD");
        AddField(metadata, "Atalho (opcional)", _shortcut, "Pressione a combinação desejada");
        _shortcut.PreviewKeyDown += CaptureShortcut;
        AddField(metadata, "Frases do Jey (opcional)", _phrases, "Uma frase por linha");
        metadata.Children.Add(StudioText("Use {{nome}} nas frases para capturar valores e nas etapas para reutilizá-los.", 11));
        metadata.Children.Add(BuildWorkflowAppearance());
        metadata.Children.Add(_isComponent);
        metadata.Children.Add(_inputsSummary);
        metadata.Children.Add(StudioText("Componentes recebem valores pelas variáveis de entrada e podem ser chamados por vários fluxos. Edite o componente para atualizar todos os usos.", 11));
        metadata.Children.Add(_focusIfAlreadyOpen); metadata.Children.Add(_blockJmdroidExecution);
        var variables = variableNames?.OrderBy(name => name).ToArray() ?? [];
        if (variables.Length > 0) metadata.Children.Add(StudioText("Variáveis disponíveis: " + string.Join(", ", variables.Select(name => $"{{{{{name}}}}}")), 11));
        properties.Items.Add(new TabItem { Header = "Workflow", Content = new ScrollViewer { Content = metadata, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        properties.Items.Add(new TabItem { Header = "Variáveis", Content = _variableValues });
        if (_name.Text.Length == 0) properties.SelectedIndex = 1;
        Grid.SetColumn(properties, 2); grid.Children.Add(properties);
        layout.Children.Add(grid);
        return layout;
    }

    private void RenderStudioGraph()
    {
        _studioCanvas.Children.Clear();
        _studioCount.Text = $"{_steps.Count} etapa(s) · arraste para reordenar";
        _inputsSummary.Text = "Entradas: " + string.Join(", ", WorkflowEditingPolicy.Inputs(_steps.Select(ToModel)));
        _studioCanvas.Width = _compact ? 340 : 570;
        _studioCanvas.Height = Math.Max(420, _steps.Count * NodeStride + 110);
        if (_steps.Count == 0)
        {
            var empty = StudioText("Comece pelo seu jeito de trabalhar\n\nGrave uma sequência no computador ou adicione ações pela biblioteca.\n\nDepois selecione cada etapa para revisar seus alvos, valores e conexões.", 15);
            empty.Width = 290; Canvas.SetLeft(empty, 40); Canvas.SetTop(empty, 60); _studioCanvas.Children.Add(empty);
            return;
        }
        for (var i = 0; i < _steps.Count; i++)
        {
            var step = _steps[i];
            if (_compact) continue;
            if (step.Action is "IfControl" or "IfVariable")
            {
                DrawEdge(i, ResolveTarget(step.TrueTargetStepId, i + 1), "Sim", Brushes.LightGreen, 390);
                DrawEdge(i, step.UseExplicitControlTargets ? ResolveTarget(step.FalseTargetStepId, i + 1) : Math.Min(_steps.Count, i + step.SkipStepsWhenFalse + 1), "Não", Brushes.SandyBrown, 470);
            }
            else if (step.Action == "Jump") DrawEdge(i, ResolveTarget(step.JumpTargetStepId, _steps.Count), "Ir", Brushes.SkyBlue, 430);
            else DrawEdge(i, i + 1, "", Brushes.DimGray, 390);
        }
        for (var i = 0; i < _steps.Count; i++)
        {
            var index = i; var step = _steps[i];
            var body = new StackPanel();
            body.Children.Add(StudioText($"{i + 1:00}   {(step.Breakpoint ? "⏸ " : "")}{WorkflowStudioPolicy.Label(step.Action)}", 13, true));
            var summary = WorkflowEditingPolicy.Summary(ToModel(step));
            if (step.Group.Length > 0) summary = $"[{step.Group}] {summary}";
            if (_progress.TryGetValue(step.Id, out var executionProgress)) summary = $"{WorkflowExecutionSession.StateLabel(executionProgress.State)} · {executionProgress.ElapsedMilliseconds} ms · {summary}";
            if (summary.Length > 100) summary = summary[..100] + "…";
            var preview = StudioText(summary.Length == 0 ? "Selecione para configurar" : summary, 11);
            preview.MaxHeight = _compact ? 18 : 32; preview.Margin = new Thickness(0, _compact ? 2 : 6, 0, 0); body.Children.Add(preview);
            if (!_compact && step.Action is "IfControl" or "IfVariable" or "Jump")
            {
                var routes = new WrapPanel();
                if (step.Action == "Jump") AddRouteButton(routes, "Conectar destino", step.Id, "Jump");
                else { AddRouteButton(routes, "Sim →", step.Id, "True"); AddRouteButton(routes, "Não →", step.Id, "False"); }
                body.Children.Add(routes);
            }
            var node = new Border { Width = 310, Height = NodeHeight, Padding = new Thickness(_compact ? 6 : 12), CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), BorderBrush = _progress.GetValueOrDefault(step.Id)?.State == "failed" ? Brushes.OrangeRed :
                    index == _selectedIndex || _selectedSteps.Contains(step.Id) ? Brushes.YellowGreen : Brushes.DimGray,
                BorderThickness = new Thickness(index == _selectedIndex ? 2 : 1), Child = body, Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = step.Disabled ? .5 : 1, AllowDrop = true, ToolTip = step.Value, Focusable = true };
            Canvas.SetLeft(node, _compact ? 10 : 30); Canvas.SetTop(node, 28 + i * NodeStride); _studioCanvas.Children.Add(node);
            Point? dragStart = null;
            node.MouseLeftButtonDown += (_, e) => { dragStart = e.GetPosition(node); node.Focus(); };
            node.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || dragStart is not { } start) return;
                var current = e.GetPosition(node);
                if (Math.Abs(current.X - start.X) + Math.Abs(current.Y - start.Y) < 8) return;
                dragStart = null;
                System.Windows.DragDrop.DoDragDrop(node, new DataObject("JMD.WorkflowStep", step.Id), DragDropEffects.Move);
            };
            node.MouseLeftButtonUp += (_, e) =>
            {
                dragStart = null;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                { if (!_selectedSteps.Add(step.Id)) _selectedSteps.Remove(step.Id); RenderStudioGraph(); }
                else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                { for (var selected = Math.Min(_selectedIndex, index); selected <= Math.Max(_selectedIndex, index); selected++) _selectedSteps.Add(_steps[selected].Id); RenderStudioGraph(); }
                else { _selectedSteps.Clear(); _selectedSteps.Add(step.Id); SelectStudioStep(index); }
                e.Handled = true;
            };
            node.KeyDown += (_, e) => { if (e.Key == Key.Enter) { SelectStudioStep(index); e.Handled = true; } };
            node.Drop += (_, e) =>
            {
                if (e.Data.GetData("JMD.WorkflowStep") is not string id) return;
                var from = _steps.FindIndex(item => item.Id == id);
                if (from >= 0) TryMoveStep(from, index);
                e.Handled = true;
            };
        }
        var end = StudioText("FIM", 11, true); Canvas.SetLeft(end, 160); Canvas.SetTop(end, 35 + _steps.Count * NodeStride); _studioCanvas.Children.Add(end);
        UpdateHistoryButtons();
    }

    private int ResolveTarget(string id, int fallback) => string.IsNullOrWhiteSpace(id) ? fallback : _steps.FindIndex(step => step.Id == id);
    private void DrawEdge(int from, int to, string label, Brush color, double lane)
    {
        if (to <= from || to > _steps.Count) return;
        var startY = 28 + from * NodeStride + NodeHeight;
        var endY = 28 + to * NodeStride;
        var line = new System.Windows.Shapes.Polyline { Stroke = color, StrokeThickness = 2, IsHitTestVisible = false };
        if (to == from + 1 && label.Length == 0) line.Points = new PointCollection { new(185, startY), new(185, endY) };
        else line.Points = new PointCollection { new(340, startY - 50), new(lane, startY - 50), new(lane, endY + 40), new(340, endY + 40) };
        _studioCanvas.Children.Add(line);
        var arrow = new System.Windows.Shapes.Polygon { Fill = color, IsHitTestVisible = false,
            Points = to == from + 1 && label.Length == 0 ? new PointCollection { new(180, endY - 6), new(190, endY - 6), new(185, endY) } : new PointCollection { new(340, endY + 40), new(348, endY + 35), new(348, endY + 45) } };
        _studioCanvas.Children.Add(arrow);
        if (label.Length > 0) { var text = StudioText(label, 10); text.Foreground = color; Canvas.SetLeft(text, lane + 5); Canvas.SetTop(text, startY - 48); _studioCanvas.Children.Add(text); }
    }

    private void AddRouteButton(Panel panel, string label, string id, string route)
    {
        var button = AddStudioButton(panel, label, () =>
        {
            _connectingFrom = id; _connectingRoute = route;
            StudioStatus("Selecione no diagrama a etapa posterior que receberá esta conexão.");
        });
        button.Padding = new Thickness(6, 3, 6, 3); button.FontSize = 10;
    }

    private void SelectStudioStep(int index)
    {
        SyncSteps(); CommitEdit();
        if (_connectingFrom.Length > 0)
        {
            var source = _steps.FindIndex(step => step.Id == _connectingFrom);
            if (source < 0 || index <= source) { StudioStatus("Escolha uma etapa posterior à origem da conexão.", true); return; }
            var step = _steps[source];
            if (_connectingRoute == "Jump") step.JumpTargetStepId = _steps[index].Id;
            else { step.UseExplicitControlTargets = true; if (_connectingRoute == "True") step.TrueTargetStepId = _steps[index].Id; else step.FalseTargetStepId = _steps[index].Id; }
            _connectingFrom = ""; _connectingRoute = "";
            CommitEdit();
        }
        _selectedIndex = index;
        if (_propertiesTabs is not null) _propertiesTabs.SelectedIndex = 0;
        RenderSteps();
    }

    private IEnumerable<(string Source, string Target)> Connections() => _steps.SelectMany(step =>
        step.Action == "Jump" ? new[] { (step.Id, step.JumpTargetStepId) } : step.Action is "IfControl" or "IfVariable" && step.UseExplicitControlTargets
            ? new[] { (step.Id, step.TrueTargetStepId), (step.Id, step.FalseTargetStepId) } : Array.Empty<(string, string)>());

    private void TryMoveStep(int from, int to)
    {
        SyncSteps(); CommitEdit();
        if (to < 0 || from < 0 || to >= _steps.Count || from == to) return;
        var order = _steps.Select(step => step.Id).ToList(); var id = order[from]; order.RemoveAt(from); order.Insert(to, id);
        if (!WorkflowStudioPolicy.HasValidForwardTargets(order, Connections())) { StudioStatus("Essa ordem deixaria uma conexão voltando para trás. Ajuste a conexão primeiro.", true); return; }
        var item = _steps[from]; _steps.RemoveAt(from); _steps.Insert(to, item); _selectedIndex = to;
        CommitEdit(); RenderSteps();
    }

    private void AddStudioStep(string action)
    {
        SyncSteps(); CommitEdit();
        var value = action switch { "Repeat" => "3", "ForEach" => "{{lista}}", "Wait" => "1000", "Key" => "Tab", "Shortcut" => "Ctrl+L", "Click" => "0.5,0.5", "WaitWindow" => "process:notepad", _ => "" };
        var index = _steps.Count == 0 ? 0 : Math.Min(_selectedIndex + 1, _steps.Count);
        _steps.Insert(index, new(action, value, 0) { WindowBounds = action is "ResizeWindow" or "PrepareWindow" ? "100,100,1280,720" : "", VariableName = action == "ForEach" ? "item" : "" }); _selectedIndex = index;
        if (_propertiesTabs is not null) _propertiesTabs.SelectedIndex = 0;
        CommitEdit(); RenderSteps();
    }

    private void DuplicateStep(int index)
    {
        var models = Steps; CommitEdit();
        var clone = models[index].Clone(renewId: true);
        _steps.Insert(index + 1, ToDraft(clone)); _selectedIndex = index + 1; CommitEdit(); RenderSteps();
    }

    private string SerializeDrafts() => JsonSerializer.Serialize(_steps.Select(ToModel));

    private static StepDraft ToDraft(CustomWorkflowStep step) => new(step.Action, step.Value, step.DelayMilliseconds, step.RepeatCount,
        step.TimeoutMilliseconds, step.MonitorDeviceName, step.ControlCondition, step.SkipStepsWhenFalse, step.MouseAction,
        step.ChromeProfileDirectory, step.VariableName, step.DisplayText)
    {
        Id = step.Id, WindowBounds = step.WindowBounds, WindowState = step.WindowState, CapturedMonitorBounds = step.CapturedMonitorBounds,
        ReadyControl = step.ReadyControl, AllowMonitorFallback = step.AllowMonitorFallback, Label = step.Label, Group = step.Group, Disabled = step.Disabled,
        Breakpoint = step.Breakpoint, WaitForTarget = step.WaitForTarget, RetryCount = step.RetryCount, RecordedLiteral = step.RecordedLiteral, UseExplicitControlTargets = step.UseExplicitControlTargets, TrueTargetStepId = step.TrueTargetStepId,
        FalseTargetStepId = step.FalseTargetStepId, ExpectedControlValue = step.ExpectedControlValue, JumpTargetStepId = step.JumpTargetStepId,
        InputMappings = step.InputMappings, OutputMappings = step.OutputMappings
    };

    private void CommitEdit()
    {
        var current = SerializeDrafts();
        if (_historySnapshot.Length > 0 && current != _historySnapshot) { _undo.Push(_historySnapshot); _redo.Clear(); }
        _historySnapshot = current; UpdateHistoryButtons();
    }

    private void UndoStep()
    {
        SyncSteps(); CommitEdit(); if (_undo.Count == 0) return;
        _redo.Push(_historySnapshot); RestoreSnapshot(_undo.Pop());
    }
    private void RedoStep()
    {
        // Preserve redo unless the current form really changed.
        SyncSteps(); CommitEdit(); if (_redo.Count == 0) return;
        _undo.Push(_historySnapshot); RestoreSnapshot(_redo.Pop());
    }
    private void RestoreSnapshot(string snapshot)
    {
        _steps.Clear(); _steps.AddRange((JsonSerializer.Deserialize<List<CustomWorkflowStep>>(snapshot) ?? []).Select(ToDraft));
        _historySnapshot = snapshot; _connectingFrom = ""; RenderSteps(); UpdateHistoryButtons();
    }
    private void UpdateHistoryButtons() { if (_undoButton is not null) _undoButton.IsEnabled = _undo.Count > 0; if (_redoButton is not null) _redoButton.IsEnabled = _redo.Count > 0; }

    private void BeginRecording()
    {
        if (_recordingOverlay is not null || _testing) return;
        SyncSteps(); CommitEdit();
        var replaceIds = _replaceRecording ? SelectedIndexes().Select(index => _steps[index].Id).ToHashSet() : [];
        _replaceRecording = false;
        var overlay = new WorkflowRecordingOverlay(); _recordingOverlay = overlay;
        DesktopModeChanged?.Invoke(true);
        RecordingStateChanged?.Invoke(true);
        Hide();
        overlay.Closed += (_, _) =>
        {
            _recordingOverlay = null;
            RecordingStateChanged?.Invoke(false);
            DesktopModeChanged?.Invoke(false);
            if (_closed) return;
            if (overlay.SavedSteps is { Count: > 0 } captured)
            {
                var insertAt = _steps.Count == 0 ? 0 : _selectedIndex + 1;
                if (replaceIds.Count > 0)
                {
                    var first = _steps.FindIndex(step => replaceIds.Contains(step.Id));
                    if (Connections().Any(edge => !replaceIds.Contains(edge.Source) && replaceIds.Contains(edge.Target)))
                    { StudioStatus("A seleção recebe conexões; a gravação foi inserida após a seleção para preservar os destinos.", true); }
                    else { insertAt = Math.Max(0, first); _steps.RemoveAll(step => replaceIds.Contains(step.Id)); _selectedSteps.Clear(); }
                }
                var recorded = WorkflowStudioPolicy.ImportRecording(captured).Select(ToDraft).ToList();
                _steps.InsertRange(insertAt, recorded); _selectedIndex = insertAt; CommitEdit(); RenderSteps();
                if (_propertiesTabs is not null) _propertiesTabs.SelectedIndex = 0;
                StudioStatus($"Gravação adicionada: {captured.Count} etapa(s). Revise os alvos e salve o workflow.");
            }
            Show(); Activate();
        };
        overlay.Show();
    }

    private Task TestStudioWorkflowAsync() => StartTestAsync();

    private void StudioStatus(string text, bool error = false) { _testStatus.Text = text; _testStatus.Foreground = error ? Brushes.OrangeRed : Brushes.LightGray; }
    private static TextBlock StudioText(string text, double size = 12, bool bold = false) => new() { Text = text, Foreground = Brushes.LightGray, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) };
    private static Button AddStudioButton(Panel panel, string label, Action action, bool primary = false)
    {
        var button = MakeButton(label, primary); button.Margin = new Thickness(0, 0, 5, 5);
        button.Style = (Style)System.Windows.Application.Current.FindResource(primary ? "JeyPrimaryButtonStyle" : "JeySecondaryButtonStyle");
        button.Click += (_, _) => action(); panel.Children.Add(button); return button;
    }
}
