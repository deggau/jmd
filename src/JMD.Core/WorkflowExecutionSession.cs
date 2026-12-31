namespace JMD.Core;

public sealed record WorkflowStepProgress(string StepId, int Index, string State, long ElapsedMilliseconds,
    string Message, IReadOnlyDictionary<string, string> Variables);

/// <summary>One execution's cancellation, stepping, breakpoints and diagnostics.</summary>
public sealed class WorkflowExecutionSession : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _resume = new(0, 1);
    private bool _stepOnce;
    public CancellationToken Token => _stop.Token;
    public bool IsPaused { get; private set; }
    public bool PauseRequested { get; private set; }
    public int StartIndex { get; init; }
    public int? EndIndex { get; init; }
    public IntPtr WindowHandle { get; set; }
    public Dictionary<string, string> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> SecretNames { get; } = new(StringComparer.OrdinalIgnoreCase);
    public event Action<WorkflowStepProgress>? Progress;

    public static string StateLabel(string state) => state switch
    {
        "running" => "Executando", "paused" => "Pausada", "succeeded" => "Concluída", "failed" => "Falhou",
        "retrying" => "Tentando novamente", "skipped" => "Desativada", "stopped" => "Interrompida", _ => state
    };

    public void Pause() => PauseRequested = true;
    public void Continue(bool oneStep = false)
    {
        _stepOnce = oneStep;
        PauseRequested = false;
        if (IsPaused && _resume.CurrentCount == 0) _resume.Release();
    }
    public void Stop() => _stop.Cancel();

    public async Task BeforeStepAsync(CustomWorkflowStep step, int index, IReadOnlyDictionary<string, string> variables)
    {
        Token.ThrowIfCancellationRequested();
        if (PauseRequested || step.Breakpoint)
        {
            IsPaused = true;
            Report(step, index, "paused", 0, "Execução pausada antes desta etapa.", variables);
            try { await _resume.WaitAsync(Token); }
            finally { IsPaused = false; }
        }
        if (_stepOnce) { PauseRequested = true; _stepOnce = false; }
        Report(step, index, "running", 0, $"Executando {step.Label switch { { Length: > 0 } label => label, _ => WorkflowStudioPolicy.Label(step.Action) }}…", variables);
    }

    public void Report(CustomWorkflowStep step, int index, string state, long elapsed, string message,
        IReadOnlyDictionary<string, string> variables)
    {
        var visible = variables.ToDictionary(pair => pair.Key, pair => SecretNames.Contains(pair.Key) ? "••••••" : pair.Value,
            StringComparer.OrdinalIgnoreCase);
        foreach (var pair in variables.Where(pair => SecretNames.Contains(pair.Key) && pair.Value.Length > 0))
            message = message.Replace(pair.Value, "••••••", StringComparison.Ordinal);
        Progress?.Invoke(new(step.Id, index, state, elapsed, message, visible));
    }
    public void Dispose() { _stop.Cancel(); _stop.Dispose(); _resume.Dispose(); }
}
