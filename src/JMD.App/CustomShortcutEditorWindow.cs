using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FormsScreen = System.Windows.Forms.Screen;
using JMD.Core;
using JMD.Windows;
using MessageBox = System.Windows.MessageBox;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;

namespace JMD.App;

internal sealed partial class CustomShortcutEditorWindow : Window
{
    private readonly TextBox _name = CreateBox(36);
    private readonly TextBox _shortcut = CreateBox(36);
    private readonly TextBox _phrases = CreateBox(64, multiline: true);
    private readonly CheckBox _focusIfAlreadyOpen = new() { Content = "Se já estiver aberto, trazer para frente", Foreground = Brushes.White, FontSize = 12, Margin = new Thickness(2, 8, 0, 0) };
    private readonly CheckBox _blockJmdroidExecution = new() { Content = "Bloquear execução pelo JMDroid (Android)", Foreground = Brushes.White, FontSize = 12, Margin = new Thickness(2, 8, 0, 0) };
    private readonly StackPanel _stepsPanel = new();
    private readonly List<StepDraft> _steps = [];
    private IReadOnlyList<WorkflowJmdCommandOption> _workflowCommandOptions = [];
    private IReadOnlyList<WorkflowCallOption> _workflowCallOptions = [];
    private readonly Func<CustomShortcutEditorWindow, string?>? _validate;
    private readonly Func<CustomShortcutEditorWindow, Task<bool>>? _testWorkflow;
    private ControlInspectorWindow? _controlInspector;
    private bool _closed;
    private bool _accepted;
    private readonly TextBlock _testStatus = new()
    {
        Text = "O teste executa as etapas no programa ou endereço configurado.",
        Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)),
        FontSize = 11,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(2, 8, 2, 0)
    };

    public string CommandName => _name.Text.Trim();
    public string Shortcut => _shortcut.Text.Trim();
    public string[] VoicePhrases => _phrases.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public bool FocusIfAlreadyOpen => _focusIfAlreadyOpen.IsChecked == true;
    public bool BlockJmdroidExecution => _blockJmdroidExecution.IsChecked == true;
    public async Task<bool> ShowEditorDialogAsync()
    {
        _accepted = false;
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = Owner;
        var ownerWasEnabled = owner?.IsEnabled ?? false;
        void OnClosed(object? sender, EventArgs args) => completion.TrySetResult(_accepted);
        Closed += OnClosed;
        try
        {
            // WPF ShowDialog ends its modal loop when Hide is called. Recording,
            // inspection and testing hide the Studio temporarily; keep the edit
            // session alive until Close so Save still reaches the settings store.
            if (owner is not null) owner.IsEnabled = false;
            Show();
            return await completion.Task;
        }
        finally
        {
            Closed -= OnClosed;
            if (owner is not null) owner.IsEnabled = ownerWasEnabled;
        }
    }

    private void CompleteDialog(bool accepted)
        => WorkflowDialogClosePolicy.Close(accepted, result => _accepted = result, Close);

    public List<CustomWorkflowStep> Steps
    {
        get
        {
            SyncSteps();
            return _steps.Select(ToModel).ToList();
        }
    }

    public CustomShortcutEditorWindow(CustomShortcutEntry? existing = null, IEnumerable<string>? existingPhrases = null,
        IEnumerable<string>? variableNames = null, Func<CustomShortcutEditorWindow, string?>? validate = null,
        Func<CustomShortcutEditorWindow, Task<bool>>? testWorkflow = null, string? initialTarget = null, CustomShortcutEntry? template = null,
        IEnumerable<(string Name, string Id)>? workflowCommandOptions = null,
        IEnumerable<(string Name, string Id)>? workflowCallOptions = null,
        string? applicationKey = null, string? applicationName = null)
    {
        _workflowIconDataUrl = (existing ?? template)?.IconDataUrl;
        _applicationScopeKey = applicationKey ?? (existing ?? template)?.ApplicationKey ?? "";
        _applicationScopeName = applicationName ?? (existing ?? template)?.ApplicationName ?? "";
        _restrictToApplication = _applicationScopeKey.Length > 0;
        _validate = validate;
        _testWorkflow = testWorkflow;
        _workflowCommandOptions = (workflowCommandOptions ?? []).Select(option => new WorkflowJmdCommandOption(option.Name, option.Id)).ToArray();
        _isComponent.IsChecked = (existing ?? template)?.IsComponent == true;
        _workflowCallOptions = (workflowCallOptions ?? []).Select(option => new WorkflowCallOption(option.Name, option.Id)).ToArray();
        if (existing is not null)
        {
            _name.Text = existing.Name;
            _shortcut.Text = existing.Shortcut;
            _focusIfAlreadyOpen.IsChecked = existing.FocusIfAlreadyOpen;
            _blockJmdroidExecution.IsChecked = !existing.AllowJmdroidExecution;
            _phrases.Text = string.Join(Environment.NewLine, existingPhrases ?? []);
            if (existing.Steps.Count > 0)
                _steps.AddRange(existing.Steps.Select(ToDraft));
            else if (!string.IsNullOrWhiteSpace(existing.Target))
                _steps.Add(new StepDraft("Open", existing.Target, 0));
        }
        else if (template is not null)
        {
            _name.Text = template.Name;
            _focusIfAlreadyOpen.IsChecked = template.FocusIfAlreadyOpen;
            _shortcut.Text = template.Shortcut;
            _blockJmdroidExecution.IsChecked = !template.AllowJmdroidExecution;
            _phrases.Text = string.Join(Environment.NewLine, existingPhrases ?? []);
            _steps.AddRange(template.Steps.Select(ToDraft));
        }
        if (_steps.Count == 0 && !string.IsNullOrWhiteSpace(initialTarget))
        {
            var launchAction = WorkflowLaunchTargetPolicy.IsUrlTarget(initialTarget) ? "OpenUrl" : "OpenProgram";
            _steps.Add(new StepDraft(string.IsNullOrWhiteSpace(initialTarget) ? "Open" : launchAction,
                initialTarget?.Trim() ?? string.Empty, 0));
        }

        Title = "Workflow Studio";
        Width = Math.Min(1380, SystemParameters.WorkArea.Width);
        Height = Math.Min(850, SystemParameters.WorkArea.Height);
        MinWidth = 1000;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31));
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var outer = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(23, 25, 31)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(58, 62, 72)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18)
        };
        Content = outer;
        Closed += (_, _) =>
        {
            _closed = true;
            _controlInspector?.Close();
            _controlInspector = null;
            _recordingOverlay?.Close();
        };
        var layout = new DockPanel();
        outer.Child = layout;
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var cancel = MakeButton("Cancelar", false);
        cancel.Click += (_, _) => CompleteDialog(false);
        var save = MakeButton(IsComponent ? "Salvar componente" : "Salvar workflow", true);
        _isComponent.Checked += (_, _) => save.Content = "Salvar componente";
        _isComponent.Unchecked += (_, _) => save.Content = "Salvar workflow";
        save.Margin = new Thickness(8, 0, 0, 0);
        save.Click += (_, _) =>
        {
            var error = _validate?.Invoke(this);
            if (error is not null)
            {
                if (CommandName.Length == 0 && _propertiesTabs is not null) { _propertiesTabs.SelectedIndex = 1; _name.Focus(); }
                MessageBox.Show(this, error, "Workflow inválido", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            CompleteDialog(true);
        };
        footer.Children.Add(cancel);
        footer.Children.Add(save);

        var heading = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(0, 0, 0, 4),
            Cursor = System.Windows.Input.Cursors.SizeAll,
            Child = new TextBlock { Text = "Workflow Studio · " + (existing is null ? "Novo workflow" : "Editar workflow"), Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold }
        };
        heading.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        DockPanel.SetDock(heading, Dock.Top);
        layout.Children.Add(heading);

        var status = _testStatus;
        DockPanel.SetDock(status, Dock.Bottom);
        layout.Children.Add(status);
        layout.Children.Add(BuildStudioContent(variableNames));
        InitializeProductivity();
        RenderSteps();
        _historySnapshot = SerializeDrafts();
        UpdateHistoryButtons();
        Loaded += (_, _) => { _name.Focus(); if (RecordOnOpen) Dispatcher.BeginInvoke(new Action(BeginRecording)); };
    }

    private void RenderSteps()
    {
        _renderingProperties = true;
        foreach (var draft in _steps) draft.ClearControls();
        _stepsPanel.Children.Clear();
        _selectedIndex = Math.Clamp(_selectedIndex, 0, Math.Max(0, _steps.Count - 1));
        RenderStudioGraph();
        if (_steps.Count == 0)
            _stepsPanel.Children.Add(new TextBlock { Text = "Adicione uma ação pela biblioteca ou inicie uma gravação.", Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10) });
        for (var index = 0; index < _steps.Count; index++)
        {
            if (index != _selectedIndex) continue;
            var stepIndex = index;
            var step = _steps[index];
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(49, 52, 61)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var body = new StackPanel();
            card.Child = body;
            var heading = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
            DockPanel.SetDock(actions, Dock.Right);
            heading.Children.Add(actions);
            heading.Children.Add(new TextBlock { Text = $"Etapa {index + 1}", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            body.Children.Add(heading);
            AddSmallAction("↑", "Mover para cima", () => MoveStep(stepIndex, -1));
            AddSmallAction("↓", "Mover para baixo", () => MoveStep(stepIndex, 1));
            AddSmallAction("⧉", "Duplicar etapa", () => DuplicateStep(stepIndex));
            AddSmallAction("Remover", "Remover etapa", () => RemoveStep(stepIndex));
            void AddSmallAction(string text, string tooltip, Action action)
            {
                var button = MakeButton(text, false);
                button.Padding = new Thickness(7, 3, 7, 3);
                button.Margin = new Thickness(4, 0, 0, 0);
                button.ToolTip = tooltip;
                button.Click += (_, _) => action();
                actions.Children.Add(button);
            }

            var typeOptions = new[]
            {
                new WorkflowStepTypeOption(0, "Abrir programa"), new WorkflowStepTypeOption(1, "Abrir URL"),
                new WorkflowStepTypeOption(2, "Pressionar tecla"), new WorkflowStepTypeOption(3, "Digitar texto"),
                new WorkflowStepTypeOption(4, "Aguardar"), new WorkflowStepTypeOption(5, "Focar campo ou botão"),
                new WorkflowStepTypeOption(6, "Aguardar janela"), new WorkflowStepTypeOption(7, "Aguardar controle"),
                new WorkflowStepTypeOption(8, "Se controle corresponder"), new WorkflowStepTypeOption(9, "Clique na janela"),
                new WorkflowStepTypeOption(10, "Reposicionar janela"), new WorkflowStepTypeOption(11, "Falar texto em voz alta"),
                new WorkflowStepTypeOption(12, "Solicitar valor"), new WorkflowStepTypeOption(13, "Definir variável"),
                new WorkflowStepTypeOption(14, "Copiar texto"), new WorkflowStepTypeOption(15, "Copiar hiperlink"),
                new WorkflowStepTypeOption(16, "Colar área de transferência"), new WorkflowStepTypeOption(17, "Ir para etapa"),
                new WorkflowStepTypeOption(18, "Ouvir resposta por voz"), new WorkflowStepTypeOption(19, "Se variável corresponder"),
                new WorkflowStepTypeOption(20, "Executar comando do JMD"), new WorkflowStepTypeOption(21, "Chamar workflow"),
                new WorkflowStepTypeOption(22, "Ler texto de controle"), new WorkflowStepTypeOption(23, "Mostrar notificação"),
                new WorkflowStepTypeOption(24, "Clicar em controle"), new WorkflowStepTypeOption(25, "Preencher campo"), new WorkflowStepTypeOption(26, "Atalho de teclado"),
                new WorkflowStepTypeOption(27, "Maximizar janela"), new WorkflowStepTypeOption(28, "Mover e redimensionar janela"),
                new WorkflowStepTypeOption(29, "Repetir N vezes"), new WorkflowStepTypeOption(30, "Para cada linha"), new WorkflowStepTypeOption(31, "Fim da repetição"),
                new WorkflowStepTypeOption(32, "Clicar por imagem"), new WorkflowStepTypeOption(33, "Aguardar imagem"), new WorkflowStepTypeOption(34, "Ler texto da tela (OCR)"), new WorkflowStepTypeOption(35, "Preparar janela gravada")
            }.OrderBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var type = new ComboBox { Margin = new Thickness(0, 8, 0, 5), Padding = new Thickness(6, 4, 6, 4), ItemsSource = typeOptions, DisplayMemberPath = nameof(WorkflowStepTypeOption.Name) };
            var selectedKind = step.Action switch
            {
                "Open" => WorkflowLaunchTargetPolicy.IsUrlTarget(step.Value) ? 1 : 0,
                "OpenProgram" => 0, "OpenUrl" => 1, "Key" => 2, "Type" => 3, "Wait" => 4, "Focus" => 5,
                "WaitWindow" => 6, "WaitControl" => 7, "IfControl" => 8, "Click" => 9, "PositionWindow" => 10, "Speak" => 11,
                "PromptVariable" => 12, "SetVariable" => 13, "CopyText" => 14, "CopyHyperlink" => 15, "PasteClipboard" => 16, "Jump" => 17,
                "ListenVoice" => 18, "IfVariable" => 19, "JmdCommand" => -1, "RunCommand" => 20, "CallWorkflow" => 21, "ReadControl" => 22, "Notify" => 23, "ClickControl" => 24, "SetControlValue" => 25, "Shortcut" => 26, "MaximizeWindow" => 27, "ResizeWindow" => 28, "Repeat" => 29, "ForEach" => 30, "EndLoop" => 31, "ClickImage" => 32, "WaitImage" => 33, "ReadScreenText" => 34, "PrepareWindow" => 35, _ => 3
            };
            type.SelectedItem = typeOptions.FirstOrDefault(option => option.Kind == selectedKind);
            if (step.Action == "JmdCommand")
            {
                type.IsEditable = true;
                type.IsReadOnly = true;
                type.Text = "Ação antiga do JMD (remova esta etapa)";
            }
            body.Children.Add(type);
            var literal = new CheckBox { Content = "Texto literal · não expandir {{variaveis}}", Foreground = Brushes.White,
                IsChecked = step.RecordedLiteral, Margin = new Thickness(2, 8, 2, 8) };
            literal.Checked += (_, _) => step.RecordedLiteral = true;
            literal.Unchecked += (_, _) => step.RecordedLiteral = false;
            body.Children.Add(literal);

            var value = CreateBox(step.Action is "Type" or "Speak" ? 68 : 36, multiline: step.Action is "Type" or "Speak");
            value.Text = step.Value;
            var variableName = CreateBox(34);
            variableName.Text = step.VariableName;
            var variablePanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            var variableLabel = new TextBlock { Text = "Nome da variável", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 2) };
            variablePanel.Children.Add(variableLabel);
            variablePanel.Children.Add(variableName);
            var workflowCommand = new ComboBox { ItemsSource = _workflowCommandOptions, DisplayMemberPath = nameof(WorkflowJmdCommandOption.Name),
                Margin = new Thickness(2, 4, 2, 0), Padding = new Thickness(6, 4, 6, 4),
                SelectedItem = _workflowCommandOptions.FirstOrDefault(option => option.Id == step.Value) ?? _workflowCommandOptions.FirstOrDefault() };
            var workflowCommandPanel = new StackPanel { Margin = new Thickness(2, 4, 2, 0) };
            workflowCommandPanel.Children.Add(new TextBlock { Text = "Comando", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(0, 0, 2, 2) });
            workflowCommandPanel.Children.Add(workflowCommand);
            var workflowCall = new ComboBox { ItemsSource = _workflowCallOptions, DisplayMemberPath = nameof(WorkflowCallOption.Name),
                Margin = new Thickness(2, 4, 2, 0), Padding = new Thickness(6, 4, 6, 4),
                SelectedItem = _workflowCallOptions.FirstOrDefault(option => option.Id == step.Value) ?? _workflowCallOptions.FirstOrDefault() };
            var inputMappings = CreateBox(58, multiline: true);
            inputMappings.Text = step.InputMappings;
            var outputMappings = CreateBox(58, multiline: true);
            outputMappings.Text = step.OutputMappings;
            var workflowCallPanel = new StackPanel { Margin = new Thickness(2, 4, 2, 0) };
            workflowCallPanel.Children.Add(new TextBlock { Text = "Workflow", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(0, 0, 2, 2) });
            workflowCallPanel.Children.Add(workflowCall);
            workflowCallPanel.Children.Add(new TextBlock { Text = "Entradas · variável do workflow chamado = valor (use {{variavel}} do workflow atual)", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 5, 2, 2), TextWrapping = TextWrapping.Wrap });
            workflowCallPanel.Children.Add(inputMappings);
            workflowCallPanel.Children.Add(new TextBlock { Text = "Saídas · variável do workflow atual = variável retornada", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 5, 2, 2), TextWrapping = TextWrapping.Wrap });
            workflowCallPanel.Children.Add(outputMappings);
            var windowBounds = CreateBox(34);
            windowBounds.Text = step.WindowBounds;
            windowBounds.ToolTip = "Ex.: 100,100,1280,720. X e Y podem ser negativos em monitores à esquerda ou acima do principal.";
            var windowBoundsPanel = BuildWindowBoundsEditor(step, windowBounds);
            body.Children.Add(windowBoundsPanel);
            var displayText = CreateBox(step.Action == "SetControlValue" ? 90 : 34, multiline: step.Action == "SetControlValue");
            displayText.Text = step.DisplayText;
            var displayTextPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            var displayTextLabel = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 2) };
            displayTextPanel.Children.Add(displayTextLabel);
            displayTextPanel.Children.Add(displayText);
            var chromeProfiles = ChromeProfileService.GetProfiles().ToList();
            if (!string.IsNullOrWhiteSpace(step.ChromeProfileDirectory) &&
                chromeProfiles.All(profile => profile.DirectoryName != step.ChromeProfileDirectory))
                chromeProfiles.Add(new ChromeProfileOption($"{step.ChromeProfileDirectory} (perfil não encontrado)", step.ChromeProfileDirectory));
            var chromeProfile = new ComboBox { ItemsSource = chromeProfiles, DisplayMemberPath = nameof(ChromeProfileOption.DisplayName),
                Margin = new Thickness(2, 4, 2, 0), Padding = new Thickness(6, 4, 6, 4) };
            chromeProfile.SelectedItem = chromeProfiles.FirstOrDefault(profile => profile.DirectoryName == step.ChromeProfileDirectory) ?? chromeProfiles[0];
            var chromeProfilePanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            chromeProfilePanel.Children.Add(new TextBlock { Text = "Perfil do Chrome", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 2) });
            chromeProfilePanel.Children.Add(chromeProfile);
            var valueLabel = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 3) };
            var selectTarget = MakeButton("Escolher campo no aplicativo", false);
            selectTarget.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            selectTarget.Padding = new Thickness(8, 4, 8, 4);
            selectTarget.Margin = new Thickness(2, 3, 0, 2);
            selectTarget.ToolTip = "Oculta o editor para selecionar o campo diretamente no aplicativo.";
            selectTarget.Click += (_, _) => OpenControlInspector((target, isPosition) =>
            {
                if (_closed || !_steps.Contains(step)) return;
                SyncSteps();
                step.Value = target;
                step.Action = isPosition ? "Click" : step.Action is "IfControl" or "WaitControl" or "ClickControl" or "SetControlValue" ? step.Action : "Focus";
                if (step.TypeBox is not null)
                {
                    var newKind = step.Action switch { "Focus" => 5, "WaitControl" => 7, "IfControl" => 8, "Click" => 9, "ClickControl" => 24, "SetControlValue" => 25, _ => GetStepTypeKind(step.TypeBox) };
                    step.TypeBox.SelectedItem = typeOptions.FirstOrDefault(option => option.Kind == newKind);
                }
                CommitEdit();
                RenderSteps();
            });
            var delay = CreateBox(34);
            delay.Text = step.DelayMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var repeatCount = CreateBox(34);
            repeatCount.Width = 84;
            repeatCount.Text = step.RepeatCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var repeatPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 6, 2, 0) };
            repeatPanel.Children.Add(new TextBlock { Text = "Repetir a tecla (1–100 vezes)", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            repeatPanel.Children.Add(repeatCount);
            var timeout = CreateBox(34);
            timeout.Width = 100;
            timeout.Text = step.TimeoutMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var timeoutPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 6, 2, 0) };
            timeoutPanel.Children.Add(new TextBlock { Text = "Tempo limite (ms; voz: 500–120000)", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            timeoutPanel.Children.Add(timeout);
            var monitorOptions = new[] { new MonitorOption("Padrão do Windows", string.Empty) }
                .Concat(FormsScreen.AllScreens.Select(screen => new MonitorOption(
                    $"{screen.DeviceName} · {screen.Bounds.Width} × {screen.Bounds.Height}{(screen.Primary ? " · principal" : string.Empty)}",
                    screen.DeviceName)));
            if (!string.IsNullOrWhiteSpace(step.MonitorDeviceName) &&
                !monitorOptions.Any(option => option.DeviceName.Equals(step.MonitorDeviceName, StringComparison.OrdinalIgnoreCase)))
                monitorOptions = monitorOptions.Append(new MonitorOption($"{step.MonitorDeviceName} · não conectado", step.MonitorDeviceName));
            var monitorOptionList = monitorOptions.ToArray();
            var monitor = new ComboBox { ItemsSource = monitorOptionList, DisplayMemberPath = nameof(MonitorOption.Display),
                Margin = new Thickness(2, 4, 2, 0), Padding = new Thickness(6, 4, 6, 4) };
            monitor.SelectedItem = monitorOptionList.FirstOrDefault(option => option.DeviceName.Equals(step.MonitorDeviceName, StringComparison.OrdinalIgnoreCase)) ?? monitorOptionList[0];
            var monitorPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            monitorPanel.Children.Add(new TextBlock { Text = "Monitor de destino", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 2) });
            monitorPanel.Children.Add(monitor);
            var controlConditions = new[] { "Existe", "Não existe", "Habilitado", "Desabilitado", "Controle visível", "Marcado", "Desmarcado", "Valor igual a", "Valor diferente de", "Valor contém", "Valor não contém", "Janela visível", "Janela em primeiro plano" };
            var variableConditions = new[] { "Está vazio", "Tem valor", "É igual a", "É diferente de", "Contém", "Não contém", "É verdadeiro", "É falso" };
            var condition = new ComboBox { ItemsSource = step.Action == "IfVariable" ? variableConditions : controlConditions,
                Margin = new Thickness(2, 4, 2, 0), Padding = new Thickness(6, 4, 6, 4), SelectedIndex = GetConditionIndex(step.ControlCondition, step.Action == "IfVariable") };
            var conditionPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            conditionPanel.Children.Add(new TextBlock { Text = "Condição", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 2) });
            conditionPanel.Children.Add(condition);
            var expectedValue = CreateBox(34);
            expectedValue.Text = step.ExpectedControlValue;
            var expectedValuePanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            expectedValuePanel.Children.Add(new TextBlock { Text = "Valor esperado (aceita {{variáveis}})", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 2) });
            expectedValuePanel.Children.Add(expectedValue);
            var routeOptions = new List<WorkflowTargetOption> { new("Próxima etapa", string.Empty) };
            routeOptions.AddRange(_steps.Select((candidate, i) => (candidate, i)).Where(pair => pair.i > stepIndex)
                .Select(pair => new WorkflowTargetOption($"Etapa {pair.i + 1} · {ActionLabel(pair.candidate.Action)}", pair.candidate.Id)));
            var trueTarget = CreateTargetCombo(routeOptions, step.TrueTargetStepId);
            var falseTarget = CreateTargetCombo(routeOptions, step.FalseTargetStepId);
            var trueTargetPanel = MakeRoutePanel("Se verdadeiro", trueTarget);
            var falseTargetPanel = MakeRoutePanel("Se falso", falseTarget);
            var jumpTarget = CreateTargetCombo(routeOptions.Skip(1).ToList(), step.JumpTargetStepId);
            var jumpTargetPanel = MakeRoutePanel("Ir para", jumpTarget);
            var skipCount = CreateBox(34);
            skipCount.Width = 84;
            skipCount.Text = step.SkipStepsWhenFalse.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var skipPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 6, 2, 0) };
            skipPanel.Children.Add(new TextBlock { Text = "Se não corresponder, pular próximas etapas", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            skipPanel.Children.Add(skipCount);
            var mouseAction = new ComboBox { ItemsSource = new[] { "Clique", "Clique duplo", "Botão direito", "Rolar para cima", "Rolar para baixo" },
                Margin = new Thickness(2, 4, 2, 0), Padding = new Thickness(6, 4, 6, 4), SelectedIndex = step.MouseAction switch
                { "DoubleClick" => 1, "RightClick" => 2, "ScrollUp" => 3, "ScrollDown" => 4, _ => 0 } };
            var mousePanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            mousePanel.Children.Add(new TextBlock { Text = "Ação do mouse", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 2) });
            mousePanel.Children.Add(mouseAction);
            var delayLabel = new TextBlock { Text = "Pausa após a etapa (ms, opcional)", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 6, 2, 3) };
            body.Children.Add(valueLabel);
            body.Children.Add(value);
            var browseFile = MakeButton("Escolher arquivo ou programa…", false);
            browseFile.Margin = new Thickness(0, 5, 0, 5);
            browseFile.Click += (_, _) =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "Arquivo ou programa do workflow" };
                if (picker.ShowDialog(this) == true) value.Text = $"\"{picker.FileName}\"";
            };
            body.Children.Add(browseFile);
            body.Children.Add(selectTarget);
            body.Children.Add(variablePanel);
            body.Children.Add(workflowCommandPanel);
            body.Children.Add(workflowCallPanel);
            body.Children.Add(displayTextPanel);
            body.Children.Add(chromeProfilePanel);
            body.Children.Add(repeatPanel);
            body.Children.Add(timeoutPanel);
            body.Children.Add(monitorPanel);
            body.Children.Add(conditionPanel);
            body.Children.Add(expectedValuePanel);
            body.Children.Add(trueTargetPanel);
            body.Children.Add(falseTargetPanel);
            body.Children.Add(jumpTargetPanel);
            body.Children.Add(skipPanel);
            body.Children.Add(mousePanel);
            body.Children.Add(delayLabel);
            body.Children.Add(delay);
            void UpdateKind()
            {
                var kind = GetStepTypeKind(type);
                browseFile.Visibility = kind == 0 ? Visibility.Visible : Visibility.Collapsed;
                displayTextLabel.Text = kind == 25 ? "Texto para preencher (vazio limpa o campo)" : "Texto visível do hiperlink";
                displayText.Height = kind == 25 ? 90 : 34;
                displayText.AcceptsReturn = kind == 25;
                displayText.TextWrapping = kind == 25 ? TextWrapping.Wrap : TextWrapping.NoWrap;
                valueLabel.Visibility = Visibility.Visible;
                value.Visibility = Visibility.Visible;
                switch (kind)
                {
                    case 24:
                    case 25:
                        valueLabel.Text = "Controle · id:AutomationId ou name:nome acessível";
                        value.ToolTip = "Prefira um identificador único. Use Escolher campo no aplicativo.";
                        delayLabel.Text = "Pausa após a interação (ms)";
                        break;
                    case 26:
                        valueLabel.Text = "Atalho de teclado";
                        value.ToolTip = "Ex.: Ctrl+L, Alt+Tab, Ctrl+Shift+Tab.";
                        delayLabel.Text = "Pausa após o atalho (ms)";
                        break;
                    case 0:
                        valueLabel.Text = "Programa e parâmetros";
                        value.ToolTip = "Ex.: notepad.exe ou explorer.exe \"C:\\Pasta com espaços\"";
                        value.Height = 36; value.AcceptsReturn = false;
                        value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "Aguardar após abrir (ms, opcional; padrão 1000 ms)";
                        break;
                    case 1:
                        valueLabel.Text = "Endereço da página";
                        value.ToolTip = "Informe um endereço http:// ou https://. Ex.: https://example.com/pedidos/{{pedidoId}}";
                        value.Height = 36; value.AcceptsReturn = false;
                        value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "Aguardar após abrir (ms, opcional; padrão 1000 ms)";
                        break;
                    case 2:
                        valueLabel.Text = "Tecla";
                        value.ToolTip = "Ex.: Tab, Enter, Escape, Backspace, F1, seta para baixo";
                        value.Height = 36; value.AcceptsReturn = false;
                        value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "Pausa após a tecla (ms, opcional)";
                        break;
                    case 3:
                        valueLabel.Text = "Texto literal para digitar";
                        value.ToolTip = "O texto será digitado no campo que estiver com foco";
                        value.Height = 68; value.AcceptsReturn = true;
                        value.TextWrapping = TextWrapping.Wrap;
                        delayLabel.Text = "Pausa após digitar (ms, opcional)";
                        break;
                    case 4:
                        valueLabel.Text = "Tempo de espera (ms)";
                        value.ToolTip = "Informe um valor entre 1 e 60000 ms";
                        value.Height = 36; value.AcceptsReturn = false;
                        value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "";
                        break;
                    case 5:
                        valueLabel.Text = "Nome acessível ou AutomationId do campo ou botão";
                        value.ToolTip = "Use Copiar ID no inspetor (id:Salvar) ou informe name:Salvar. Busca restrita à janela ativa.";
                        value.Height = 36; value.AcceptsReturn = false;
                        value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "Pausa após focar (ms, opcional)";
                        break;
                    case 6:
                        valueLabel.Text = "Título da janela ou process:nome-do-processo";
                        value.ToolTip = "Ex.: TeamViewer ou process:TeamViewer. Aguarda até o tempo limite.";
                        value.Height = 36; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "Pausa após encontrar (ms, opcional)";
                        break;
                    case 7:
                    case 8:
                        valueLabel.Text = "Controle: id:AutomationId ou name:nome acessível";
                        value.ToolTip = "Use Copiar ID no inspetor para copiar um identificador inequívoco.";
                        value.Height = 36; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "Pausa após verificar (ms, opcional)";
                        break;
                    case 9:
                        valueLabel.Text = "Posição relativa à janela (copie com Shift + clique no inspetor)";
                        value.ToolTip = "Ex.: 0.42,0.68. As coordenadas acompanham a janela ao mover para outro monitor.";
                        value.Height = 36; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "Pausa após clicar (ms, opcional)";
                        break;
                    case 32:
                    case 33:
                        valueLabel.Text = "Arquivo da imagem de referência";
                        value.ToolTip = "Use uma imagem PNG do alvo, na mesma escala da janela de execução.";
                        delayLabel.Text = "Pausa após localizar a imagem (ms)";
                        break;
                    case 34:
                        valueLabel.Visibility = value.Visibility = Visibility.Collapsed;
                        variableLabel.Text = "Guardar texto reconhecido na variável";
                        delayLabel.Text = "Pausa após reconhecer texto (ms)";
                        break;
                    case 29:
                        valueLabel.Text = "Quantidade de repetições (0–10000; aceita {{variavel}})";
                        delayLabel.Text = "Pausa após iniciar (ms)";
                        break;
                    case 30:
                        valueLabel.Text = "Lista de valores · um por linha (ou {{lista}})";
                        value.Height = 90; value.AcceptsReturn = true; value.TextWrapping = TextWrapping.Wrap;
                        variableLabel.Text = "Variável do item atual";
                        delayLabel.Text = "Pausa após iniciar (ms)";
                        break;
                    case 31:
                        valueLabel.Visibility = value.Visibility = Visibility.Collapsed;
                        delayLabel.Text = "Pausa após cada repetição (ms)";
                        break;
                    case 35:
                    case 27:
                    case 28:
                        valueLabel.Text = "Título da janela ou process:nome-do-processo (vazio = janela ativa)";
                        value.ToolTip = "Ex.: process:notepad. Deixe vazio para usar a janela da etapa anterior.";
                        value.Height = 36; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "Pausa após ajustar a janela (ms, opcional)";
                        break;
                    case 11:
                        valueLabel.Text = "Texto que o Jey vai falar";
                        value.ToolTip = "Use {{hora}} e {{data}} para inserir os valores atuais quando o workflow executar.";
                        value.Height = 68; value.AcceptsReturn = true;
                        value.TextWrapping = TextWrapping.Wrap;
                        delayLabel.Text = "Pausa após falar (ms, opcional)";
                        break;
                    case 12:
                        valueLabel.Text = "Pergunta exibida ao executar";
                        value.ToolTip = "Ex.: Digite o número da tarefa";
                        value.Height = 36; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "";
                        variableLabel.Text = "Guardar resposta na variável";
                        break;
                    case 13:
                        valueLabel.Text = "Valor para guardar (use {{variavel}} para compor textos)";
                        value.ToolTip = "Ex.: https://exemplo.com/tasks/{{taskId}}";
                        value.Height = 50; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.Wrap;
                        delayLabel.Text = "";
                        variableLabel.Text = "Nome da variável";
                        break;
                    case 18:
                        valueLabel.Visibility = Visibility.Collapsed;
                        value.Visibility = Visibility.Collapsed;
                        delayLabel.Text = "";
                        variableLabel.Text = "Guardar transcrição na variável";
                        break;
                    case 19:
                        valueLabel.Text = "Nome da variável a verificar";
                        value.ToolTip = "Use uma variável capturada em uma etapa anterior.";
                        value.Height = 36; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "";
                        break;
                    case 20:
                        valueLabel.Visibility = Visibility.Collapsed;
                        value.Visibility = Visibility.Collapsed;
                        delayLabel.Text = "";
                        break;
                    case 21:
                        valueLabel.Visibility = Visibility.Collapsed;
                        value.Visibility = Visibility.Collapsed;
                        delayLabel.Text = "";
                        break;
                    case 22:
                        valueLabel.Text = "Nome ou ID do controle";
                        value.ToolTip = "Use o inspetor para copiar o AutomationId ou o nome acessível.";
                        variableLabel.Text = "Guardar texto na variável";
                        variablePanel.Visibility = Visibility.Visible;
                        delayLabel.Text = "";
                        break;
                    case 23:
                        valueLabel.Text = "Mensagem";
                        value.ToolTip = "Aceita {{variaveis}} capturadas ou definidas em etapas anteriores.";
                        delayLabel.Text = "";
                        break;
                    case 14:
                        valueLabel.Text = "Texto para copiar (use {{variavel}})";
                        value.ToolTip = "O texto expandido será colocado na área de transferência.";
                        value.Height = 50; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.Wrap;
                        delayLabel.Text = "";
                        break;
                    case 15:
                        valueLabel.Text = "Endereço do hiperlink (use {{variavel}})";
                        value.ToolTip = "Será copiado como link formatado, com o texto visível escolhido abaixo.";
                        value.Height = 50; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.Wrap;
                        delayLabel.Text = "";
                        break;
                    case 16:
                        valueLabel.Text = "";
                        value.ToolTip = "Cola o conteúdo atual da área de transferência na janela ativa.";
                        valueLabel.Visibility = Visibility.Collapsed;
                        value.Visibility = Visibility.Collapsed;
                        delayLabel.Text = "";
                        break;
                    case 17:
                        valueLabel.Visibility = Visibility.Collapsed; value.Visibility = Visibility.Collapsed;
                        delayLabel.Text = "";
                        break;
                    default:
                        valueLabel.Text = "Título da janela ou process:nome-do-processo (vazio = janela ativa)";
                        value.ToolTip = "Move e centraliza a janela no monitor selecionado, mantendo seu tamanho.";
                        value.Height = 36; value.AcceptsReturn = false; value.TextWrapping = TextWrapping.NoWrap;
                        delayLabel.Text = "Pausa após mover (ms, opcional)";
                        break;
                }
                delayLabel.Visibility = kind == 4 ? Visibility.Collapsed : Visibility.Visible;
                delay.Visibility = kind == 4 ? Visibility.Collapsed : Visibility.Visible;
                if (kind is 12 or 13 or 14 or 15 or 16 or 22 or 23) { delayLabel.Visibility = Visibility.Collapsed; delay.Visibility = Visibility.Collapsed; }
                variablePanel.Visibility = kind is 12 or 13 or 18 or 22 or 30 or 34 ? Visibility.Visible : Visibility.Collapsed;
                workflowCommandPanel.Visibility = kind == 20 ? Visibility.Visible : Visibility.Collapsed;
                workflowCallPanel.Visibility = kind == 21 ? Visibility.Visible : Visibility.Collapsed;
                if (kind == 18) variableLabel.Text = "Guardar transcrição na variável";
                else if (kind == 12) variableLabel.Text = "Guardar resposta na variável";
                else if (kind == 13) variableLabel.Text = "Nome da variável";
                else if (kind == 22) variableLabel.Text = "Guardar texto na variável";
                literal.Visibility = kind is 3 or 25 ? Visibility.Visible : Visibility.Collapsed;
                displayTextPanel.Visibility = kind is 15 or 25 ? Visibility.Visible : Visibility.Collapsed;
                windowBoundsPanel.Visibility = kind is 28 or 34 or 35 ? Visibility.Visible : Visibility.Collapsed;
                repeatPanel.Visibility = kind == 2 ? Visibility.Visible : Visibility.Collapsed;
                timeoutPanel.Visibility = kind is 6 or 7 or 18 or 32 or 33 or 35 ? Visibility.Visible : Visibility.Collapsed;
                monitorPanel.Visibility = kind is 0 or 1 or 10 or 35 ? Visibility.Visible : Visibility.Collapsed;
                chromeProfilePanel.Visibility = kind == 1 ? Visibility.Visible : Visibility.Collapsed;
                if (kind is 12 or 13 or 14 or 15 or 16) chromeProfilePanel.Visibility = Visibility.Collapsed;
                var conditionOptions = kind == 19 ? variableConditions : controlConditions;
                if (!ReferenceEquals(condition.ItemsSource, conditionOptions))
                {
                    step.ControlCondition = GetConditionName(condition.SelectedIndex, ReferenceEquals(condition.ItemsSource, variableConditions));
                    condition.ItemsSource = conditionOptions;
                    condition.SelectedIndex = GetConditionIndex(step.ControlCondition, kind == 19);
                }
                conditionPanel.Visibility = kind is 8 or 19 ? Visibility.Visible : Visibility.Collapsed;
                expectedValuePanel.Visibility = (kind == 8 && condition.SelectedIndex is >= 7 and <= 10) ||
                    (kind == 19 && condition.SelectedIndex is >= 2 and <= 5) ? Visibility.Visible : Visibility.Collapsed;
                trueTargetPanel.Visibility = kind is 8 or 19 ? Visibility.Visible : Visibility.Collapsed;
                falseTargetPanel.Visibility = kind is 8 or 19 ? Visibility.Visible : Visibility.Collapsed;
                skipPanel.Visibility = (kind is 8 or 19) && !step.UseExplicitControlTargets ? Visibility.Visible : Visibility.Collapsed;
                jumpTargetPanel.Visibility = kind == 17 ? Visibility.Visible : Visibility.Collapsed;
                mousePanel.Visibility = kind == 9 ? Visibility.Visible : Visibility.Collapsed;
                selectTarget.Visibility = kind is 5 or 7 or 8 or 9 or 24 or 25 ? Visibility.Visible : Visibility.Collapsed;
                if (kind == 8 && condition.SelectedIndex is 11 or 12)
                {
                    valueLabel.Visibility = Visibility.Collapsed;
                    value.Visibility = Visibility.Collapsed;
                    selectTarget.Visibility = Visibility.Collapsed;
                }
            }
            type.SelectionChanged += (_, _) => UpdateKind();
            workflowCommand.SelectionChanged += (_, _) => UpdateKind();
            workflowCall.SelectionChanged += (_, _) => UpdateKind();
            UpdateKind();
            _stepsPanel.Children.Add(card);
            step.TypeBox = type;
            step.WorkflowCommandBox = workflowCommand;
            step.WorkflowCallBox = workflowCall;
            step.InputMappingsBox = inputMappings;
            step.OutputMappingsBox = outputMappings;
            step.ValueBox = value;
            step.SelectTargetButton = selectTarget;
            step.VariableNameBox = variableName;
            step.DisplayTextBox = displayText;
            step.WindowBoundsBox = windowBounds;
            step.DelayBox = delay;
            step.RepeatCountBox = repeatCount;
            step.TimeoutBox = timeout;
            step.MonitorBox = monitor;
            step.ConditionBox = condition;
            step.SkipCountBox = skipCount;
            step.ExpectedControlValueBox = expectedValue;
            step.TrueTargetBox = trueTarget;
            step.FalseTargetBox = falseTarget;
            step.JumpTargetBox = jumpTarget;
            step.ConditionBox.SelectionChanged += (_, _) => UpdateKind();
            trueTarget.SelectionChanged += (_, _) => { step.UseExplicitControlTargets = true; UpdateKind(); };
            falseTarget.SelectionChanged += (_, _) => { step.UseExplicitControlTargets = true; UpdateKind(); };
            step.MouseActionBox = mouseAction;
            step.ChromeProfileBox = chromeProfile;
            AddProductivityProperties(body, step);
        }
        _renderingProperties = false;
    }

    private void MoveStep(int index, int delta) => TryMoveStep(index, index + delta);

    private void RemoveStep(int index)
    {
        SyncSteps();
        var id = _steps[index].Id;
        if (Connections().Any(edge => edge.Target == id)) { StudioStatus("Esta etapa recebe uma conexão. Redirecione a conexão antes de remover.", true); return; }
        _steps.RemoveAt(index);
        CommitEdit();
        RenderSteps();
    }

    private static int GetStepTypeKind(ComboBox typeBox)
        => typeBox.SelectedItem is WorkflowStepTypeOption option ? option.Kind : -1;

    private void SyncSteps()
    {
        foreach (var step in _steps)
        {
            if (step.TypeBox is { SelectedIndex: >= 0 } typeBox && !(step.Action == "Open" && GetStepTypeKind(typeBox) is 0 or 1))
                step.Action = GetStepTypeKind(typeBox) switch
                {
                    0 => "OpenProgram", 1 => "OpenUrl", 2 => "Key", 3 => "Type", 4 => "Wait", 5 => "Focus",
                    6 => "WaitWindow", 7 => "WaitControl", 8 => "IfControl", 9 => "Click", 10 => "PositionWindow", 11 => "Speak",
                    12 => "PromptVariable", 13 => "SetVariable", 14 => "CopyText", 15 => "CopyHyperlink", 16 => "PasteClipboard", 17 => "Jump",
                    18 => "ListenVoice", 19 => "IfVariable", 20 => "RunCommand", 21 => "CallWorkflow", 22 => "ReadControl", 23 => "Notify", 24 => "ClickControl", 25 => "SetControlValue", 26 => "Shortcut", 27 => "MaximizeWindow", 28 => "ResizeWindow", 29 => "Repeat", 30 => "ForEach", 31 => "EndLoop", 32 => "ClickImage", 33 => "WaitImage", 34 => "ReadScreenText", 35 => "PrepareWindow", _ => "Type"
                };
            var kind = step.TypeBox is null ? -1 : GetStepTypeKind(step.TypeBox);
            if (step.ValueBox is not null && kind is not (17 or 18)) step.Value = step.ValueBox.Text;
            if (kind is 28 or 34 or 35 && step.WindowBoundsBox is not null) step.WindowBounds = step.WindowBoundsBox.Text;
            if (kind == 20 && step.WorkflowCommandBox?.SelectedItem is WorkflowJmdCommandOption workflowCommand) step.Value = workflowCommand.Id;
            if (kind == 21 && step.WorkflowCallBox?.SelectedItem is WorkflowCallOption workflowCall) step.Value = workflowCall.Id;
            if (kind == 21 && step.InputMappingsBox is not null) step.InputMappings = step.InputMappingsBox.Text;
            if (kind == 21 && step.OutputMappingsBox is not null) step.OutputMappings = step.OutputMappingsBox.Text;
            if (kind is 12 or 13 or 18 or 22 or 30 or 34 && step.VariableNameBox is not null) step.VariableName = step.VariableNameBox.Text.Trim();
            if (kind is 15 or 25 && step.DisplayTextBox is not null) step.DisplayText = step.DisplayTextBox.Text;
            if (kind == 1 && step.ChromeProfileBox?.SelectedItem is ChromeProfileOption chromeProfile) step.ChromeProfileDirectory = chromeProfile.DirectoryName;
            if (step.DelayBox is not null)
                step.DelayMilliseconds = int.TryParse(step.DelayBox.Text, out var milliseconds) ? milliseconds : -1;
            if (kind == 2 && step.RepeatCountBox is not null)
                step.RepeatCount = int.TryParse(step.RepeatCountBox.Text, out var count) ? count : -1;
            if (kind is 6 or 7 or 18 or 32 or 33 or 35 && step.TimeoutBox is not null)
                step.TimeoutMilliseconds = int.TryParse(step.TimeoutBox.Text, out var timeout) ? timeout : -1;
            if (kind is 0 or 1 or 10 or 35 && step.MonitorBox?.SelectedItem is MonitorOption monitor) step.MonitorDeviceName = monitor.DeviceName;
            if (kind is 8 or 19 && step.ConditionBox is not null)
                step.ControlCondition = GetConditionName(step.ConditionBox.SelectedIndex, step.Action == "IfVariable");
            if (kind is 8 or 19 && step.ExpectedControlValueBox is not null) step.ExpectedControlValue = step.ExpectedControlValueBox.Text;
            if (kind is 8 or 19 && step.UseExplicitControlTargets && step.TrueTargetBox?.SelectedItem is WorkflowTargetOption trueTarget) step.TrueTargetStepId = trueTarget.StepId;
            if (kind is 8 or 19 && step.UseExplicitControlTargets && step.FalseTargetBox?.SelectedItem is WorkflowTargetOption falseTarget) step.FalseTargetStepId = falseTarget.StepId;
            if (kind == 17 && step.JumpTargetBox?.SelectedItem is WorkflowTargetOption jumpTarget) step.JumpTargetStepId = jumpTarget.StepId;
            if (kind is 8 or 19 && !step.UseExplicitControlTargets && step.SkipCountBox is not null)
                step.SkipStepsWhenFalse = int.TryParse(step.SkipCountBox.Text, out var skipCount) ? skipCount : -1;
            if (kind == 9 && step.MouseActionBox is not null)
                step.MouseAction = step.MouseActionBox.SelectedIndex switch
                {
                    1 => "DoubleClick", 2 => "RightClick", 3 => "ScrollUp", 4 => "ScrollDown", _ => "LeftClick"
                };
        }
    }

    private void OpenControlInspector(Action<string, bool>? targetSelected = null)
    {
        var inspector = new ControlInspectorWindow(targetSelected);
        _controlInspector = inspector;
        if (Owner is not null) inspector.Owner = Owner;
        Hide();
        inspector.Closed += (_, _) =>
        {
            if (ReferenceEquals(_controlInspector, inspector)) _controlInspector = null;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closed) return;
                if (!IsVisible) Show();
                Activate();
            }));
        };
        inspector.Show();
    }

    private sealed record MonitorOption(string Display, string DeviceName);
    private sealed record WorkflowStepTypeOption(int Kind, string Name);
    private sealed record WorkflowJmdCommandOption(string Name, string Id)
    {
        public override string ToString() => Name;
    }
    private sealed record WorkflowCallOption(string Name, string Id);

    private sealed class StepDraft(string action, string value, int delayMilliseconds, int repeatCount = 1,
        int timeoutMilliseconds = 10000, string monitorDeviceName = "", string controlCondition = "Exists",
        int skipStepsWhenFalse = 1, string mouseAction = "LeftClick", string chromeProfileDirectory = "",
        string variableName = "", string displayText = "")
    {
        public string Action { get; set; } = action;
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Value { get; set; } = value;
        public string VariableName { get; set; } = variableName;
        public string DisplayText { get; set; } = displayText;
        public bool RecordedLiteral { get; set; }
        public int DelayMilliseconds { get; set; } = delayMilliseconds;
        public int RepeatCount { get; set; } = repeatCount;
        public int TimeoutMilliseconds { get; set; } = timeoutMilliseconds;
        public string MonitorDeviceName { get; set; } = monitorDeviceName;
        public string WindowBounds { get; set; } = string.Empty;
        public string WindowState { get; set; } = "Normal";
        public string CapturedMonitorBounds { get; set; } = string.Empty;
        public string ReadyControl { get; set; } = string.Empty;
        public bool AllowMonitorFallback { get; set; } = true;
        public string Label { get; set; } = string.Empty;
        public string Group { get; set; } = string.Empty;
        public bool Disabled { get; set; }
        public bool Breakpoint { get; set; }
        public bool WaitForTarget { get; set; } = true;
        public int RetryCount { get; set; }
        public TextBox? WindowBoundsBox { get; set; }
        public string ControlCondition { get; set; } = controlCondition;
        public int SkipStepsWhenFalse { get; set; } = skipStepsWhenFalse;
        public bool UseExplicitControlTargets { get; set; }
        public string TrueTargetStepId { get; set; } = string.Empty;
        public string FalseTargetStepId { get; set; } = string.Empty;
        public string ExpectedControlValue { get; set; } = string.Empty;
        public string JumpTargetStepId { get; set; } = string.Empty;
        public string MouseAction { get; set; } = mouseAction;
        public string ChromeProfileDirectory { get; set; } = chromeProfileDirectory;
        public ComboBox? TypeBox { get; set; }
        public TextBox? ValueBox { get; set; }
        public Button? SelectTargetButton { get; set; }
        public TextBox? VariableNameBox { get; set; }
        public TextBox? DisplayTextBox { get; set; }
        public TextBox? DelayBox { get; set; }
        public TextBox? RepeatCountBox { get; set; }
        public TextBox? TimeoutBox { get; set; }
        public ComboBox? MonitorBox { get; set; }
        public ComboBox? ConditionBox { get; set; }
        public TextBox? SkipCountBox { get; set; }
        public TextBox? ExpectedControlValueBox { get; set; }
        public ComboBox? TrueTargetBox { get; set; }
        public ComboBox? FalseTargetBox { get; set; }
        public ComboBox? JumpTargetBox { get; set; }
        public ComboBox? MouseActionBox { get; set; }
        public ComboBox? ChromeProfileBox { get; set; }
        public ComboBox? WorkflowCommandBox { get; set; }
        public ComboBox? WorkflowCallBox { get; set; }
        public TextBox? InputMappingsBox { get; set; }
        public TextBox? OutputMappingsBox { get; set; }
        public string InputMappings { get; set; } = string.Empty;
        public string OutputMappings { get; set; } = string.Empty;
        public void ClearControls()
        {
            TypeBox = WorkflowCommandBox = WorkflowCallBox = MonitorBox = ConditionBox = TrueTargetBox = FalseTargetBox = JumpTargetBox = MouseActionBox = ChromeProfileBox = null;
            WindowBoundsBox = InputMappingsBox = OutputMappingsBox = ValueBox = VariableNameBox = DisplayTextBox = DelayBox = RepeatCountBox = TimeoutBox = SkipCountBox = ExpectedControlValueBox = null;
            SelectTargetButton = null;
        }
    }

    private sealed record WorkflowTargetOption(string Display, string StepId)
    {
        public override string ToString() => Display;
    }

    private static ComboBox CreateTargetCombo(IEnumerable<WorkflowTargetOption> options, string selectedId)
    {
        var list = options.ToList();
        var combo = new ComboBox { ItemsSource = list, DisplayMemberPath = nameof(WorkflowTargetOption.Display), Margin = new Thickness(2, 3, 2, 0), Padding = new Thickness(6, 4, 6, 4) };
        combo.SelectedItem = list.FirstOrDefault(option => option.StepId == selectedId) ?? list.FirstOrDefault();
        return combo;
    }

    private static StackPanel MakeRoutePanel(string label, ComboBox combo)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 3, 0, 0) };
        panel.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 0) });
        panel.Children.Add(combo);
        return panel;
    }

    private static string ActionLabel(string action) => action switch
    {
        "IfControl" => "Condição", "Jump" => "Desvio", "WaitControl" => "Aguardar campo", "Focus" => "Focar campo",
        "ClickControl" => "Clicar em controle", "SetControlValue" => "Preencher campo", "Shortcut" => "Atalho",
        "Click" => "Clique", "Type" => "Digitar", "Key" => "Tecla", "Open" or "OpenProgram" or "OpenUrl" => "Abrir",
        "WaitWindow" => "Aguardar janela", "PositionWindow" => "Mover janela", "MaximizeWindow" => "Maximizar janela", "ResizeWindow" => "Mover e redimensionar janela", "PromptVariable" => "Solicitar valor",
        "SetVariable" => "Definir variável", "CopyText" => "Copiar texto", "PasteClipboard" => "Colar",
        "ListenVoice" => "Ouvir resposta por voz", "IfVariable" => "Se variável corresponder", "JmdCommand" => "Ação antiga do JMD", "RunCommand" => "Executar comando do JMD", "CallWorkflow" => "Chamar workflow", "ReadControl" => "Ler texto de controle", "Notify" => "Mostrar notificação", _ => action
    };

    private static string GetConditionName(int index, bool variable) => variable
        ? index switch { 1 => "HasValue", 2 => "Equals", 3 => "NotEquals", 4 => "Contains", 5 => "NotContains", 6 => "IsTrue", 7 => "IsFalse", _ => "IsEmpty" }
        : index switch
        {
            1 => "Missing", 2 => "Enabled", 3 => "Disabled", 4 => "Visible", 5 => "Checked", 6 => "Unchecked",
            7 => "ValueEquals", 8 => "ValueNotEquals", 9 => "ValueContains", 10 => "ValueNotContains", 11 => "WindowVisible", 12 => "WindowActive", _ => "Exists"
        };

    private static int GetConditionIndex(string condition, bool variable) => variable
        ? condition switch { "HasValue" => 1, "Equals" => 2, "NotEquals" => 3, "Contains" => 4, "NotContains" => 5, "IsTrue" => 6, "IsFalse" => 7, _ => 0 }
        : condition switch
        { "Missing" => 1, "Enabled" => 2, "Disabled" => 3, "Visible" => 4, "Checked" => 5, "Unchecked" => 6, "ValueEquals" => 7, "ValueNotEquals" => 8, "ValueContains" => 9, "ValueNotContains" => 10, "WindowVisible" => 11, "WindowActive" => 12, _ => 0 };

    private string TargetLabel(string targetId, int currentIndex)
    {
        if (string.IsNullOrEmpty(targetId)) return "próxima etapa";
        var index = _steps.FindIndex(step => step.Id == targetId);
        return index < 0 ? "etapa removida" : $"etapa {index + 1}";
    }

    private static TextBox CreateBox(double height, bool multiline = false) => new()
    {
        Height = height,
        Padding = new Thickness(9, 6, 9, 6),
        FontSize = 12,
        Foreground = Brushes.White,
        Background = new SolidColorBrush(Color.FromRgb(24, 26, 32)),
        BorderBrush = new SolidColorBrush(Color.FromRgb(65, 70, 81)),
        TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
        AcceptsReturn = multiline,
        VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
    };

    private static void AddField(Panel parent, string label, TextBox box, string hint)
    {
        var field = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
        field.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 11, Margin = new Thickness(2, 0, 2, 3) });
        box.ToolTip = hint;
        field.Children.Add(box);
        parent.Children.Add(field);
    }

    private static Button MakeButton(string text, bool primary) => new()
    {
        Content = text,
        Padding = new Thickness(13, 7, 13, 7),
        Background = primary ? new SolidColorBrush(Color.FromRgb(180, 243, 106)) : new SolidColorBrush(Color.FromRgb(42, 45, 53)),
        Foreground = primary ? new SolidColorBrush(Color.FromRgb(23, 25, 31)) : Brushes.White,
        BorderThickness = new Thickness(0)
    };

    private void CaptureShortcut(object sender, KeyEventArgs e)
    {
        var editor = sender as TextBox ?? _shortcut;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if ((key is Key.Back or Key.Delete) && Keyboard.Modifiers == ModifierKeys.None) { editor.Clear(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var modifiers = ShortcutModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= ShortcutModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= ShortcutModifiers.Shift;
        if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) modifiers |= ShortcutModifiers.Windows;
        if (modifiers != ShortcutModifiers.None)
            editor.Text = new ShortcutBinding(modifiers, KeyInterop.VirtualKeyFromKey(key)).ToString();
    }
}
