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

internal sealed class CustomShortcutEditorWindow : Window
{
    private readonly TextBox _name = CreateBox(36);
    private readonly TextBox _shortcut = CreateBox(36);
    private readonly TextBox _phrases = CreateBox(64, multiline: true);
    private readonly CheckBox _focusIfAlreadyOpen = new() { Content = "Se já estiver aberto, trazer para frente", Foreground = Brushes.White, FontSize = 12, Margin = new Thickness(2, 8, 0, 0) };
    private readonly CheckBox _blockJmdroidExecution = new() { Content = "Bloquear execução pelo JMDroid (Android)", Foreground = Brushes.White, FontSize = 12, Margin = new Thickness(2, 8, 0, 0) };
    private readonly StackPanel _stepsPanel = new();
    private readonly WrapPanel _flowMap = new() { Margin = new Thickness(2, 2, 2, 10) };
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
    public bool ShowEditorDialog()
    {
        _accepted = false;
        ShowDialog();
        return _accepted;
    }

    private void CompleteDialog(bool accepted)
        => WorkflowDialogClosePolicy.Close(accepted, result => _accepted = result, Close);

    public List<CustomWorkflowStep> Steps
    {
        get
        {
            SyncSteps();
            return _steps.Select(step => new CustomWorkflowStep
            {
                Action = step.Action,
                Id = step.Id,
                Value = step.Value,
                VariableName = step.VariableName,
                DisplayText = step.DisplayText,
                DelayMilliseconds = step.DelayMilliseconds,
                RepeatCount = step.RepeatCount,
                TimeoutMilliseconds = step.TimeoutMilliseconds,
                MonitorDeviceName = step.MonitorDeviceName,
                ControlCondition = step.ControlCondition,
                SkipStepsWhenFalse = step.SkipStepsWhenFalse,
                UseExplicitControlTargets = step.UseExplicitControlTargets,
                TrueTargetStepId = step.TrueTargetStepId,
                FalseTargetStepId = step.FalseTargetStepId,
                ExpectedControlValue = step.ExpectedControlValue,
                JumpTargetStepId = step.JumpTargetStepId,
                MouseAction = step.MouseAction,
                ChromeProfileDirectory = step.ChromeProfileDirectory,
                InputMappings = step.InputMappings,
                OutputMappings = step.OutputMappings
            }).ToList();
        }
    }

    public CustomShortcutEditorWindow(CustomShortcutEntry? existing = null, IEnumerable<string>? existingPhrases = null,
        IEnumerable<string>? variableNames = null, Func<CustomShortcutEditorWindow, string?>? validate = null,
        Func<CustomShortcutEditorWindow, Task<bool>>? testWorkflow = null, string? initialTarget = null, CustomShortcutEntry? template = null,
        IEnumerable<(string Name, string Id)>? workflowCommandOptions = null,
        IEnumerable<(string Name, string Id)>? workflowCallOptions = null)
    {
        _validate = validate;
        _testWorkflow = testWorkflow;
        _workflowCommandOptions = (workflowCommandOptions ?? []).Select(option => new WorkflowJmdCommandOption(option.Name, option.Id)).ToArray();
        _workflowCallOptions = (workflowCallOptions ?? []).Select(option => new WorkflowCallOption(option.Name, option.Id)).ToArray();
        if (existing is not null)
        {
            _name.Text = existing.Name;
            _shortcut.Text = existing.Shortcut;
            _focusIfAlreadyOpen.IsChecked = existing.FocusIfAlreadyOpen;
            _blockJmdroidExecution.IsChecked = !existing.AllowJmdroidExecution;
            _phrases.Text = string.Join(Environment.NewLine, existingPhrases ?? []);
            if (existing.Steps.Count > 0)
                _steps.AddRange(existing.Steps.Select(step => new StepDraft(step.Action, step.Value,
                    step.DelayMilliseconds, step.RepeatCount, step.TimeoutMilliseconds, step.MonitorDeviceName,
                    step.ControlCondition, step.SkipStepsWhenFalse, step.MouseAction, step.ChromeProfileDirectory,
                    step.VariableName, step.DisplayText)
                    { Id = step.Id, UseExplicitControlTargets = step.UseExplicitControlTargets,
                        TrueTargetStepId = step.TrueTargetStepId, FalseTargetStepId = step.FalseTargetStepId,
                        ExpectedControlValue = step.ExpectedControlValue, JumpTargetStepId = step.JumpTargetStepId,
                        InputMappings = step.InputMappings, OutputMappings = step.OutputMappings }));
            else if (!string.IsNullOrWhiteSpace(existing.Target))
                _steps.Add(new StepDraft("Open", existing.Target, 0));
        }
        else if (template is not null)
        {
            _name.Text = template.Name;
            _shortcut.Text = template.Shortcut;
            _blockJmdroidExecution.IsChecked = !template.AllowJmdroidExecution;
            _phrases.Text = string.Join(Environment.NewLine, existingPhrases ?? []);
            _steps.AddRange(template.Steps.Select(step => new StepDraft(step.Action, step.Value,
                step.DelayMilliseconds, step.RepeatCount, step.TimeoutMilliseconds, step.MonitorDeviceName,
                step.ControlCondition, step.SkipStepsWhenFalse, step.MouseAction, step.ChromeProfileDirectory,
                step.VariableName, step.DisplayText)
                { Id = step.Id, UseExplicitControlTargets = step.UseExplicitControlTargets,
                    TrueTargetStepId = step.TrueTargetStepId, FalseTargetStepId = step.FalseTargetStepId,
                    ExpectedControlValue = step.ExpectedControlValue, JumpTargetStepId = step.JumpTargetStepId,
                    InputMappings = step.InputMappings, OutputMappings = step.OutputMappings }));
        }
        if (_steps.Count == 0)
        {
            var launchAction = WorkflowLaunchTargetPolicy.IsUrlTarget(initialTarget) ? "OpenUrl" : "OpenProgram";
            _steps.Add(new StepDraft(string.IsNullOrWhiteSpace(initialTarget) ? "Open" : launchAction,
                initialTarget?.Trim() ?? string.Empty, 0));
        }

        Title = existing is null ? "Criar comando personalizado" : "Editar comando personalizado";
        Width = 590;
        Height = 740;
        MinWidth = 500;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        Background = new SolidColorBrush(Color.FromRgb(23, 25, 31));
        Topmost = true;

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
        };
        var layout = new DockPanel();
        outer.Child = layout;
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var cancel = MakeButton("Cancelar", false);
        cancel.Click += (_, _) => CompleteDialog(false);
        var save = MakeButton("Salvar comando", true);
        save.Margin = new Thickness(8, 0, 0, 0);
        save.Click += (_, _) =>
        {
            var error = _validate?.Invoke(this);
            if (error is not null)
            {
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
            Child = new TextBlock { Text = existing is null ? "Novo workflow" : "Editar workflow", Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold }
        };
        heading.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        DockPanel.SetDock(heading, Dock.Top);
        layout.Children.Add(heading);

        var form = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = form };
        layout.Children.Add(scroll);
        AddField(form, "Nome do comando", _name, "Nome exibido na lista de comandos");
        AddField(form, "Atalho de teclado (opcional)", _shortcut, "Clique no campo e pressione Ctrl, Alt, Shift ou Win + outra tecla");
        AddField(form, "Frases do Jey (opcional)", _phrases, "Uma frase por linha");
        form.Children.Add(new TextBlock
        {
            Text = "Use {{nome}} para capturar um trecho da frase, por exemplo: Abra a tarefa {{tarefaId}}. Na etapa Falar, use {{hora}} ou {{data}} para dizer os valores atuais automaticamente. A voz é sintetizada localmente pelo Windows.",
            Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, -4, 2, 8)
        });
        _shortcut.PreviewKeyDown += CaptureShortcut;

        var workflowHeading = new DockPanel { Margin = new Thickness(2, 14, 2, 3) };
        var inspectControl = MakeButton("Inspecionar controle", false);
        inspectControl.Padding = new Thickness(9, 5, 9, 5);
        inspectControl.ToolTip = "Esconda esta janela e mostre o nome acessível do controle sob o cursor.";
        inspectControl.Click += (_, _) => OpenControlInspector();
        var workflowActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var testButton = MakeButton("Testar workflow", false);
        testButton.ToolTip = "Executa as etapas configuradas no programa selecionado. O teste pode interagir com esse programa.";
        testButton.Click += async (_, _) =>
        {
            var runTest = _testWorkflow;
            var error = _validate?.Invoke(this);
            if (error is not null)
            {
                _testStatus.Text = error;
                _testStatus.Foreground = Brushes.OrangeRed;
                return;
            }
            if (runTest is null)
            {
                _testStatus.Text = "Não foi possível iniciar o teste do workflow.";
                _testStatus.Foreground = Brushes.OrangeRed;
                return;
            }

            testButton.IsEnabled = false;
            _testStatus.Text = "Executando o workflow…";
            _testStatus.Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167));
            try
            {
                SyncSteps();
                Hide();
                await Task.Delay(120);
                var succeeded = await runTest(this);
                if (!_closed)
                {
                    _testStatus.Text = succeeded
                        ? "Teste concluído. Confira o programa; você pode continuar editando o workflow."
                        : "O teste falhou. Confira o detalhe exibido no JMD ou no Histórico.";
                    _testStatus.Foreground = succeeded
                        ? new SolidColorBrush(Color.FromRgb(180, 243, 106))
                        : Brushes.OrangeRed;
                }
            }
            catch (Exception exception)
            {
                CriticalErrorLog.Write("Testar workflow pelo editor", exception);
                if (!_closed)
                {
                    _testStatus.Text = $"O teste falhou: {exception.Message}";
                    _testStatus.Foreground = Brushes.OrangeRed;
                }
            }
            finally
            {
                if (!_closed)
                {
                    if (!IsVisible) Show();
                    Activate();
                    testButton.IsEnabled = true;
                }
            }
        };
        testButton.Margin = new Thickness(0, 0, 6, 0);
        workflowActions.Children.Add(testButton);
        workflowActions.Children.Add(inspectControl);
        DockPanel.SetDock(workflowActions, Dock.Right);
        workflowHeading.Children.Add(workflowActions);
        workflowHeading.Children.Add(new TextBlock { Text = "Etapas do workflow", Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        form.Children.Add(workflowHeading);
        form.Children.Add(_testStatus);
        form.Children.Add(new TextBlock { Text = "As etapas são executadas na ordem abaixo. Use Solicitar valor para pedir um dado ao iniciar, Definir variável para montar um texto com {{variaveis}}, Copiar texto ou Copiar hiperlink e Colar área de transferência.", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 2, 8) });
        var availableVariables = variableNames?.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
        form.Children.Add(new TextBlock { Text = availableVariables.Length == 0
                ? "Também pode usar {{nome}} para valores de frases de voz ou variáveis globais. Variáveis definidas em etapas anteriores ficam disponíveis nas etapas seguintes."
                : $"Variáveis globais disponíveis: {string.Join(", ", availableVariables.Select(name => $"{{{{{name}}}}}"))}. Variáveis definidas em etapas anteriores também podem ser usadas.",
            Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 2, 8) });
        form.Children.Add(new TextBlock { Text = "Mapa do fluxo · selecione os destinos nas condições para criar ramificações", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 2, 2, 2) });
        form.Children.Add(_flowMap);
        form.Children.Add(_stepsPanel);
        var addStep = MakeButton("+ Adicionar etapa", false);
        addStep.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        addStep.Margin = new Thickness(0, 6, 0, 2);
        addStep.Click += (_, _) => { SyncSteps(); _steps.Add(new StepDraft("Type", "", 0)); RenderSteps(); };
        form.Children.Add(addStep);
        _focusIfAlreadyOpen.IsChecked = existing?.FocusIfAlreadyOpen == true;
        form.Children.Add(_focusIfAlreadyOpen);
        form.Children.Add(_blockJmdroidExecution);
        form.Children.Add(new TextBlock
        {
            Text = "O JMDroid poderá executar este workflow neste computador. As etapas podem abrir programas, digitar ou interagir com janelas. Ative somente para comandos que você quer controlar pelo celular.",
            Foreground = new SolidColorBrush(Color.FromRgb(220, 185, 130)), FontSize = 10, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 2, 2, 8)
        });
        RenderSteps();
        Loaded += (_, _) => _name.Focus();
    }

    private void RenderSteps()
    {
        _stepsPanel.Children.Clear();
        _flowMap.Children.Clear();
        var flowNodes = new List<Border>();
        for (var mapIndex = 0; mapIndex < _steps.Count; mapIndex++)
        {
            var mapStep = _steps[mapIndex];
            var nodeContent = new StackPanel { Width = 145 };
            nodeContent.Children.Add(new TextBlock { Text = $"{mapIndex + 1}. {ActionLabel(mapStep.Action)}", Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (mapStep.Action is "IfControl" or "IfVariable")
            {
                nodeContent.Children.Add(new TextBlock { Text = $"✓ {TargetLabel(mapStep.TrueTargetStepId, mapIndex)}", Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 9, TextWrapping = TextWrapping.Wrap });
                var falsePath = mapStep.UseExplicitControlTargets ? TargetLabel(mapStep.FalseTargetStepId, mapIndex) : $"pular {mapStep.SkipStepsWhenFalse} etapa(s)";
                nodeContent.Children.Add(new TextBlock { Text = $"✕ {falsePath}", Foreground = new SolidColorBrush(Color.FromRgb(255, 174, 120)), FontSize = 9, TextWrapping = TextWrapping.Wrap });
            }
            else if (mapStep.Action == "Jump")
                nodeContent.Children.Add(new TextBlock { Text = $"↳ {TargetLabel(mapStep.JumpTargetStepId, mapIndex)}", Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), FontSize = 9 });
            var mapNode = new Border { Background = new SolidColorBrush(Color.FromRgb(34, 37, 45)), BorderBrush = new SolidColorBrush(Color.FromRgb(83, 91, 105)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 2, 0, 2), Child = nodeContent };
            mapNode.Cursor = System.Windows.Input.Cursors.Hand;
            mapNode.ToolTip = mapStep.Action switch
            {
                "IfControl" or "IfVariable" => $"Se verdadeiro → {TargetLabel(mapStep.TrueTargetStepId, mapIndex)}\nSe falso → {(mapStep.UseExplicitControlTargets ? TargetLabel(mapStep.FalseTargetStepId, mapIndex) : "pular etapas")}",
                "Jump" => $"Ir para → {TargetLabel(mapStep.JumpTargetStepId, mapIndex)}",
                _ => "Próxima etapa"
            };
            flowNodes.Add(mapNode);
            _flowMap.Children.Add(mapNode);
            if (mapIndex < _steps.Count - 1)
                _flowMap.Children.Add(new TextBlock { Text = mapStep.Action is "IfControl" or "IfVariable" ? " ⇉ " : " → ", Foreground = new SolidColorBrush(Color.FromRgb(180, 243, 106)), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        }
        for (var index = 0; index < _steps.Count; index++)
        {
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
            flowNodes[stepIndex].MouseLeftButtonDown += (_, _) => card.BringIntoView();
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

            var type = new ComboBox { Margin = new Thickness(0, 8, 0, 5), Padding = new Thickness(6, 4, 6, 4), ItemsSource = new[]
            {
                "Abrir programa", "Abrir URL", "Pressionar tecla", "Digitar texto", "Aguardar", "Focar campo ou botão",
                "Aguardar janela", "Aguardar controle", "Se controle corresponder", "Clique na janela", "Reposicionar janela", "Falar texto em voz alta",
                "Solicitar valor", "Definir variável", "Copiar texto", "Copiar hiperlink", "Colar área de transferência", "Ir para etapa",
                "Ouvir resposta por voz", "Se variável corresponder", "Executar ação do JMD", "Executar comando do JMD", "Chamar workflow"
            } };
            type.SelectedIndex = step.Action switch
            {
                "Open" => WorkflowLaunchTargetPolicy.IsUrlTarget(step.Value) ? 1 : 0,
                "OpenProgram" => 0, "OpenUrl" => 1, "Key" => 2, "Type" => 3, "Wait" => 4, "Focus" => 5,
                "WaitWindow" => 6, "WaitControl" => 7, "IfControl" => 8, "Click" => 9, "PositionWindow" => 10, "Speak" => 11,
                "PromptVariable" => 12, "SetVariable" => 13, "CopyText" => 14, "CopyHyperlink" => 15, "PasteClipboard" => 16, "Jump" => 17,
                "ListenVoice" => 18, "IfVariable" => 19, "JmdCommand" => 20, "RunCommand" => 21, "CallWorkflow" => 22, _ => 3
            };
            body.Children.Add(type);
            var value = CreateBox(step.Action is "Type" or "Speak" ? 68 : 36, multiline: step.Action is "Type" or "Speak");
            value.Text = step.Value;
            var variableName = CreateBox(34);
            variableName.Text = step.VariableName;
            var variablePanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            var variableLabel = new TextBlock { Text = "Nome da variável", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 2) };
            variablePanel.Children.Add(variableLabel);
            variablePanel.Children.Add(variableName);
            var jmdCommands = new[]
            {
                new WorkflowJmdCommandOption("Abrir tela Sobre", "ShowAbout"),
                new WorkflowJmdCommandOption("Verificar atualizações", "CheckUpdates"),
                new WorkflowJmdCommandOption("Instalar atualização", "InstallUpdate")
            };
            var jmdCommand = new ComboBox { ItemsSource = jmdCommands, DisplayMemberPath = nameof(WorkflowJmdCommandOption.Name),
                Margin = new Thickness(2, 4, 2, 0), Padding = new Thickness(6, 4, 6, 4),
                SelectedItem = jmdCommands.FirstOrDefault(option => option.Id == step.Value) ?? jmdCommands[0] };
            var jmdCommandPanel = new StackPanel { Margin = new Thickness(2, 4, 2, 0) };
            jmdCommandPanel.Children.Add(new TextBlock { Text = "Ação do JMD", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(0, 0, 2, 2) });
            jmdCommandPanel.Children.Add(jmdCommand);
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
            var displayText = CreateBox(34);
            displayText.Text = step.DisplayText;
            var displayTextPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            displayTextPanel.Children.Add(new TextBlock { Text = "Texto visível do hiperlink", Foreground = new SolidColorBrush(Color.FromRgb(150, 155, 167)), FontSize = 10, Margin = new Thickness(2, 0, 2, 2) });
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
                step.Action = isPosition ? "Click" : step.Action is "IfControl" or "WaitControl" ? step.Action : "Focus";
                if (step.TypeBox is not null)
                    step.TypeBox.SelectedIndex = step.Action switch { "Focus" => 5, "WaitControl" => 7, "IfControl" => 8, "Click" => 9, _ => step.TypeBox.SelectedIndex };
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
            body.Children.Add(selectTarget);
            body.Children.Add(variablePanel);
            body.Children.Add(jmdCommandPanel);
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
                valueLabel.Visibility = Visibility.Visible;
                value.Visibility = Visibility.Visible;
                switch (type.SelectedIndex)
                {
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
                        valueLabel.Visibility = Visibility.Collapsed;
                        value.Visibility = Visibility.Collapsed;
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
                delayLabel.Visibility = type.SelectedIndex == 4 ? Visibility.Collapsed : Visibility.Visible;
                delay.Visibility = type.SelectedIndex == 4 ? Visibility.Collapsed : Visibility.Visible;
                if (type.SelectedIndex is 12 or 13 or 14 or 15 or 16) { delayLabel.Visibility = Visibility.Collapsed; delay.Visibility = Visibility.Collapsed; }
                variablePanel.Visibility = type.SelectedIndex is 12 or 13 or 18 ? Visibility.Visible : Visibility.Collapsed;
                jmdCommandPanel.Visibility = type.SelectedIndex == 20 ? Visibility.Visible : Visibility.Collapsed;
                workflowCommandPanel.Visibility = type.SelectedIndex == 21 ? Visibility.Visible : Visibility.Collapsed;
                workflowCallPanel.Visibility = type.SelectedIndex == 22 ? Visibility.Visible : Visibility.Collapsed;
                if (type.SelectedIndex == 20 && jmdCommand.SelectedItem is WorkflowJmdCommandOption { Id: "CheckUpdates" })
                {
                    variableLabel.Text = "Guardar resultado da consulta na variável";
                    variablePanel.Visibility = Visibility.Visible;
                }
                else if (type.SelectedIndex == 18) variableLabel.Text = "Guardar transcrição na variável";
                else if (type.SelectedIndex == 12) variableLabel.Text = "Guardar resposta na variável";
                else if (type.SelectedIndex == 13) variableLabel.Text = "Nome da variável";
                displayTextPanel.Visibility = type.SelectedIndex == 15 ? Visibility.Visible : Visibility.Collapsed;
                repeatPanel.Visibility = type.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
                timeoutPanel.Visibility = type.SelectedIndex is 6 or 7 or 18 ? Visibility.Visible : Visibility.Collapsed;
                monitorPanel.Visibility = type.SelectedIndex is 0 or 1 or 10 ? Visibility.Visible : Visibility.Collapsed;
                chromeProfilePanel.Visibility = type.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
                if (type.SelectedIndex is 12 or 13 or 14 or 15 or 16) chromeProfilePanel.Visibility = Visibility.Collapsed;
                var conditionOptions = type.SelectedIndex == 19 ? variableConditions : controlConditions;
                if (!ReferenceEquals(condition.ItemsSource, conditionOptions))
                {
                    step.ControlCondition = GetConditionName(condition.SelectedIndex, ReferenceEquals(condition.ItemsSource, variableConditions));
                    condition.ItemsSource = conditionOptions;
                    condition.SelectedIndex = GetConditionIndex(step.ControlCondition, type.SelectedIndex == 19);
                }
                conditionPanel.Visibility = type.SelectedIndex is 8 or 19 ? Visibility.Visible : Visibility.Collapsed;
                expectedValuePanel.Visibility = (type.SelectedIndex == 8 && condition.SelectedIndex is >= 7 and <= 10) ||
                    (type.SelectedIndex == 19 && condition.SelectedIndex is >= 2 and <= 5) ? Visibility.Visible : Visibility.Collapsed;
                trueTargetPanel.Visibility = type.SelectedIndex is 8 or 19 ? Visibility.Visible : Visibility.Collapsed;
                falseTargetPanel.Visibility = type.SelectedIndex is 8 or 19 ? Visibility.Visible : Visibility.Collapsed;
                skipPanel.Visibility = (type.SelectedIndex is 8 or 19) && !step.UseExplicitControlTargets ? Visibility.Visible : Visibility.Collapsed;
                jumpTargetPanel.Visibility = type.SelectedIndex == 17 ? Visibility.Visible : Visibility.Collapsed;
                mousePanel.Visibility = type.SelectedIndex == 9 ? Visibility.Visible : Visibility.Collapsed;
                selectTarget.Visibility = type.SelectedIndex is 5 or 7 or 8 or 9 ? Visibility.Visible : Visibility.Collapsed;
                if (type.SelectedIndex == 8 && condition.SelectedIndex is 11 or 12)
                {
                    valueLabel.Visibility = Visibility.Collapsed;
                    value.Visibility = Visibility.Collapsed;
                    selectTarget.Visibility = Visibility.Collapsed;
                }
            }
            type.SelectionChanged += (_, _) => UpdateKind();
            jmdCommand.SelectionChanged += (_, _) => UpdateKind();
            workflowCommand.SelectionChanged += (_, _) => UpdateKind();
            workflowCall.SelectionChanged += (_, _) => UpdateKind();
            UpdateKind();
            _stepsPanel.Children.Add(card);
            step.TypeBox = type;
            step.JmdCommandBox = jmdCommand;
            step.WorkflowCommandBox = workflowCommand;
            step.WorkflowCallBox = workflowCall;
            step.InputMappingsBox = inputMappings;
            step.OutputMappingsBox = outputMappings;
            step.ValueBox = value;
            step.SelectTargetButton = selectTarget;
            step.VariableNameBox = variableName;
            step.DisplayTextBox = displayText;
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
        }
    }

    private void MoveStep(int index, int delta)
    {
        SyncSteps();
        var destination = index + delta;
        if (destination < 0 || destination >= _steps.Count) return;
        (_steps[index], _steps[destination]) = (_steps[destination], _steps[index]);
        RenderSteps();
    }

    private void RemoveStep(int index)
    {
        SyncSteps();
        _steps.RemoveAt(index);
        RenderSteps();
    }

    private void SyncSteps()
    {
        foreach (var step in _steps)
        {
            if (step.TypeBox is not null)
                step.Action = step.TypeBox.SelectedIndex switch
                {
                    0 => "OpenProgram", 1 => "OpenUrl", 2 => "Key", 3 => "Type", 4 => "Wait", 5 => "Focus",
                    6 => "WaitWindow", 7 => "WaitControl", 8 => "IfControl", 9 => "Click", 10 => "PositionWindow", 11 => "Speak",
                    12 => "PromptVariable", 13 => "SetVariable", 14 => "CopyText", 15 => "CopyHyperlink", 16 => "PasteClipboard", 17 => "Jump",
                    18 => "ListenVoice", 19 => "IfVariable", 20 => "JmdCommand", 21 => "RunCommand", 22 => "CallWorkflow", _ => "Type"
                };
            if (step.ValueBox is not null && step.TypeBox?.SelectedIndex is not (17 or 18 or 20)) step.Value = step.ValueBox.Text;
            if (step.TypeBox?.SelectedIndex == 20 && step.JmdCommandBox?.SelectedItem is WorkflowJmdCommandOption jmdCommand) step.Value = jmdCommand.Id;
            if (step.TypeBox?.SelectedIndex == 21 && step.WorkflowCommandBox?.SelectedItem is WorkflowJmdCommandOption workflowCommand) step.Value = workflowCommand.Id;
            if (step.TypeBox?.SelectedIndex == 22 && step.WorkflowCallBox?.SelectedItem is WorkflowCallOption workflowCall) step.Value = workflowCall.Id;
            if (step.InputMappingsBox is not null) step.InputMappings = step.InputMappingsBox.Text;
            if (step.OutputMappingsBox is not null) step.OutputMappings = step.OutputMappingsBox.Text;
            if (step.VariableNameBox is not null) step.VariableName = step.VariableNameBox.Text.Trim();
            if (step.DisplayTextBox is not null) step.DisplayText = step.DisplayTextBox.Text;
            if (step.ChromeProfileBox?.SelectedItem is ChromeProfileOption chromeProfile) step.ChromeProfileDirectory = chromeProfile.DirectoryName;
            if (step.DelayBox is not null)
                step.DelayMilliseconds = int.TryParse(step.DelayBox.Text, out var milliseconds) ? milliseconds : -1;
            if (step.RepeatCountBox is not null)
                step.RepeatCount = int.TryParse(step.RepeatCountBox.Text, out var count) ? count : -1;
            if (step.TimeoutBox is not null)
                step.TimeoutMilliseconds = int.TryParse(step.TimeoutBox.Text, out var timeout) ? timeout : -1;
            if (step.MonitorBox?.SelectedItem is MonitorOption monitor) step.MonitorDeviceName = monitor.DeviceName;
            if (step.ConditionBox is not null)
                step.ControlCondition = GetConditionName(step.ConditionBox.SelectedIndex, step.Action == "IfVariable");
            if (step.ExpectedControlValueBox is not null) step.ExpectedControlValue = step.ExpectedControlValueBox.Text;
            if (step.TrueTargetBox?.SelectedItem is WorkflowTargetOption trueTarget) step.TrueTargetStepId = trueTarget.StepId;
            if (step.FalseTargetBox?.SelectedItem is WorkflowTargetOption falseTarget) step.FalseTargetStepId = falseTarget.StepId;
            if (step.JumpTargetBox?.SelectedItem is WorkflowTargetOption jumpTarget) step.JumpTargetStepId = jumpTarget.StepId;
            if (step.SkipCountBox is not null)
                step.SkipStepsWhenFalse = int.TryParse(step.SkipCountBox.Text, out var skipCount) ? skipCount : -1;
            if (step.MouseActionBox is not null)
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
        public int DelayMilliseconds { get; set; } = delayMilliseconds;
        public int RepeatCount { get; set; } = repeatCount;
        public int TimeoutMilliseconds { get; set; } = timeoutMilliseconds;
        public string MonitorDeviceName { get; set; } = monitorDeviceName;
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
        public ComboBox? JmdCommandBox { get; set; }
        public ComboBox? WorkflowCommandBox { get; set; }
        public ComboBox? WorkflowCallBox { get; set; }
        public TextBox? InputMappingsBox { get; set; }
        public TextBox? OutputMappingsBox { get; set; }
        public string InputMappings { get; set; } = string.Empty;
        public string OutputMappings { get; set; } = string.Empty;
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
        "Click" => "Clique", "Type" => "Digitar", "Key" => "Tecla", "Open" or "OpenProgram" or "OpenUrl" => "Abrir",
        "WaitWindow" => "Aguardar janela", "PositionWindow" => "Mover janela", "PromptVariable" => "Solicitar valor",
        "SetVariable" => "Definir variável", "CopyText" => "Copiar texto", "PasteClipboard" => "Colar",
        "ListenVoice" => "Ouvir resposta por voz", "IfVariable" => "Se variável corresponder", "JmdCommand" => "Executar ação do JMD", "RunCommand" => "Executar comando do JMD", "CallWorkflow" => "Chamar workflow", _ => action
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
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if ((key is Key.Back or Key.Delete) && Keyboard.Modifiers == ModifierKeys.None) { _shortcut.Clear(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var modifiers = ShortcutModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= ShortcutModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= ShortcutModifiers.Shift;
        if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) modifiers |= ShortcutModifiers.Windows;
        if (modifiers != ShortcutModifiers.None)
            _shortcut.Text = new ShortcutBinding(modifiers, KeyInterop.VirtualKeyFromKey(key)).ToString();
    }
}
