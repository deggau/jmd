namespace JMD.Core;

public sealed record WorkflowStudioAction(string Action, string Name, string Category, string Hint);
public sealed record WorkflowRecordedStep(string Action, string Value, string DisplayText = "", string MouseAction = "LeftClick", int RepeatCount = 1, bool ReplacesPreviousClick = false,
    string WindowBounds = "", string MonitorDeviceName = "", string CapturedMonitorBounds = "", string WindowState = "Normal");
public sealed record WorkflowRecordingEvent(string WindowTarget, WorkflowRecordedStep Step, bool IsSensitive = false, int Generation = 0);

/// <summary>Turns explicitly recorded interactions into the same steps used by existing workflows.</summary>
public sealed class WorkflowRecordingSession
{
    public const int MaximumSteps = 5000;
    private readonly List<WorkflowRecordedStep> _steps = [];
    private string _window = string.Empty;
    private bool _merge = true;
    public IReadOnlyList<WorkflowRecordedStep> Steps => _steps.ToArray();
    public bool IsPaused { get; private set; }
    public int OmittedSensitiveEvents { get; private set; }

    public void SetPaused(bool paused) { IsPaused = paused; _merge = false; _window = string.Empty; }

    public bool Add(WorkflowRecordingEvent interaction)
    {
        if (IsPaused) return false;
        if (interaction.IsSensitive) { OmittedSensitiveEvents++; _merge = false; return false; }
        if (!WorkflowStepActionPolicy.IsSupported(interaction.Step.Action)) return false;
        if (interaction.Step.Action == "WaitWindow")
        {
            if (interaction.Step.Value == _window) return false;
            if (_steps.Count >= MaximumSteps) throw new InvalidOperationException("Limite de gravação atingido.");
            _window = interaction.Step.Value;
            _steps.Add(interaction.Step);
            _merge = false;
            return true;
        }
        var changeWindow = !string.IsNullOrWhiteSpace(interaction.WindowTarget) && interaction.WindowTarget != _window;
        if (changeWindow && _steps.Count + 2 > MaximumSteps) throw new InvalidOperationException("Limite de gravação atingido. Salve esta gravação antes de continuar.");
        if (changeWindow)
        {
            _steps.Add(new("WaitWindow", interaction.WindowTarget));
            _window = interaction.WindowTarget;
            _merge = false;
        }
        var previous = _steps.LastOrDefault();
        var next = interaction.Step;
        if (_merge && (next.ReplacesPreviousClick || next.Action == "Click" && next.MouseAction == "DoubleClick") && previous?.Action is "Click" or "ClickControl" or "Focus")
        {
            _steps[^1] = next;
            return true;
        }
        if (_merge && previous is not null && previous.Action == next.Action)
        {
            if (next.Action == "SetControlValue" && previous.Value == next.Value)
            {
                _steps[^1] = next;
                return true;
            }
            if (next.Action == "Type" && previous.Value.Length + next.Value.Length <= 10000)
            {
                _steps[^1] = next with { Value = previous.Value + next.Value };
                return true;
            }
            if (next.Action == "Key" && previous.Value == next.Value && previous.RepeatCount < WorkflowRepeatPolicy.MaximumCount)
            {
                _steps[^1] = previous with { RepeatCount = previous.RepeatCount + 1 };
                return true;
            }
        }
        if (_steps.Count >= MaximumSteps) throw new InvalidOperationException("Limite de gravação atingido. Salve esta gravação antes de continuar.");
        _steps.Add(next);
        _merge = true;
        return true;
    }
}

public static class WorkflowStudioPolicy
{
    public static IReadOnlyList<WorkflowStudioAction> Actions { get; } =
    [
        new("OpenProgram", "Abrir arquivo ou programa", "Aplicativos", "Escolha um arquivo, executável ou atalho."),
        new("OpenUrl", "Abrir site", "Aplicativos", "Navegue para um endereço HTTP ou HTTPS."),
        new("WaitWindow", "Mudar de janela", "Aplicativos", "Aguarde e ative uma janela pelo título ou processo."),
        new("PositionWindow", "Organizar janela", "Aplicativos", "Posicione a janela no monitor escolhido."),
        new("MaximizeWindow", "Maximizar janela", "Aplicativos", "Maximize a janela ativa ou uma janela pelo título ou processo."),
        new("ResizeWindow", "Mover e redimensionar janela", "Aplicativos", "Defina X, Y, largura e altura da janela em pixels da tela."),
        new("PrepareWindow", "Preparar janela gravada", "Aplicativos", "Restaure monitor, posição, tamanho e estado; aguarde a janela e um controle ficarem prontos."),
        new("ClickControl", "Clicar em controle", "Interação", "Clique pelo ID ou nome acessível, sem depender da posição."),
        new("Focus", "Focar campo", "Interação", "Leve o foco ao campo ou botão escolhido."),
        new("SetControlValue", "Preencher campo", "Interação", "Substitua o valor de um campo pelo texto configurado."),
        new("Type", "Digitar texto", "Interação", "Digite no campo em foco."),
        new("Shortcut", "Atalho de teclado", "Interação", "Use Ctrl, Alt, Shift ou Win com uma tecla."),
        new("Key", "Pressionar tecla", "Interação", "Tab, Enter, Escape, setas e outras teclas."),
        new("Click", "Clique ou rolagem por posição", "Interação", "Use uma posição relativa à janela como alternativa."),
        new("Wait", "Pausa", "Controle do fluxo", "Aguarde por um intervalo em milissegundos."),
        new("WaitControl", "Aguardar controle", "Controle do fluxo", "Continue quando um campo estiver disponível."),
        new("IfControl", "Condição de controle", "Controle do fluxo", "Escolha os caminhos verdadeiro e falso."),
        new("IfVariable", "Condição de variável", "Controle do fluxo", "Decida a próxima etapa pelo valor de uma variável."),
        new("Jump", "Ir para etapa", "Controle do fluxo", "Conecte o fluxo a uma etapa posterior."),
        new("CallWorkflow", "Chamar workflow", "Controle do fluxo", "Reutilize outro workflow e mapeie entradas e saídas."),
        new("PromptVariable", "Solicitar valor", "Dados", "Peça uma entrada durante a execução."),
        new("SetVariable", "Definir variável", "Dados", "Guarde um valor para usar nas etapas seguintes."),
        new("ReadControl", "Ler campo", "Dados", "Guarde o texto de um controle em uma variável."),
        new("CopyText", "Copiar texto", "Dados", "Coloque um texto na área de transferência."),
        new("CopyHyperlink", "Copiar hiperlink", "Dados", "Copie um endereço como link formatado."),
        new("PasteClipboard", "Colar", "Dados", "Cole o conteúdo atual da área de transferência."),
        new("Speak", "Falar", "JMD", "Leia um texto em voz alta."),
        new("ListenVoice", "Ouvir resposta", "JMD", "Capture uma resposta por voz."),
        new("Notify", "Notificar", "JMD", "Mostre uma notificação."),
        new("RunCommand", "Executar comando JMD", "JMD", "Execute um dos comandos disponíveis do JMD."),
        new("ClickImage", "Clicar por imagem", "Reconhecimento visual", "Localize uma imagem única na janela e clique no centro."),
        new("WaitImage", "Aguardar imagem", "Reconhecimento visual", "Aguarde uma imagem aparecer na janela."),
        new("ReadScreenText", "Ler texto da tela (OCR)", "Reconhecimento visual", "Leia uma região com o OCR local do Windows."),
        new("Repeat", "Repetir N vezes", "Repetição", "Adicione ações até Fim da repetição."),
        new("ForEach", "Para cada linha", "Repetição", "Percorra as linhas de uma lista usando uma variável."),
        new("EndLoop", "Fim da repetição", "Repetição", "Finalize o bloco de repetição mais próximo.")
    ];

    public static string Label(string action) => action == "Open" ? "Abrir arquivo ou site" : Actions.FirstOrDefault(item => item.Action == action)?.Name ?? action;

    public static IReadOnlyList<CustomWorkflowStep> ImportRecording(IEnumerable<WorkflowRecordedStep> recording)
    {
        var imported = recording.Select(step => new CustomWorkflowStep
        {
            Action = step.Action, Value = step.Value, DisplayText = step.DisplayText, MouseAction = step.MouseAction,
            WindowBounds = step.WindowBounds, MonitorDeviceName = step.MonitorDeviceName,
            CapturedMonitorBounds = step.CapturedMonitorBounds, WindowState = step.WindowState,
            RepeatCount = step.RepeatCount, RecordedLiteral = step.Action is "Type" or "SetControlValue",
            DelayMilliseconds = step.Action is "Click" or "ClickControl" ? 150 : 0
        }).ToArray();
        for (var index = 0; index < imported.Length; index++)
        {
            if (imported[index].Action != "PrepareWindow") continue;
            var nextInteraction = imported.Skip(index + 1).TakeWhile(step => step.Action is not ("WaitWindow" or "PrepareWindow" or "Open" or "OpenProgram" or "OpenUrl"))
                .FirstOrDefault(step => step.Action is "Focus" or "ClickControl" or "SetControlValue" or "ReadControl" or "Click" or "Key" or "Shortcut" or "Type");
            if (nextInteraction?.Action is "Focus" or "ClickControl" or "SetControlValue" or "ReadControl")
                imported[index].ReadyControl = nextInteraction.Value;
        }
        return imported;
    }

    public static bool HasValidForwardTargets(IReadOnlyList<string> ids, IEnumerable<(string Source, string Target)> connections)
    {
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count) return false;
        var positions = ids.Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index, StringComparer.Ordinal);
        return connections.All(edge => string.IsNullOrWhiteSpace(edge.Target) ||
            positions.TryGetValue(edge.Source, out var from) && positions.TryGetValue(edge.Target, out var to) && to > from);
    }
}
