using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using JMD.Core;
using JMD.Windows;

namespace JMD.App;

internal sealed class ApplicationToolboxController : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Func<IReadOnlyList<ApplicationToolboxProfile>> _profiles;
    private readonly Action<ApplicationToolboxProfile> _save;
    private readonly Func<ApplicationWindowContext, IReadOnlyList<ToolboxCommandOption>> _commands;
    private readonly Func<string, ApplicationWindowContext, Task> _execute;
    private readonly Func<ApplicationWindowContext, bool, Task<string?>> _createWorkflow;
    private readonly Func<bool> _suppressed;
    private readonly Action<string> _error;
    private readonly Action<Window> _prepareWindow;
    private readonly ApplicationToolboxWindow _window = new();
    private readonly WinEventDelegate _foregroundCallback;
    private readonly IntPtr _foregroundHook, _locationHook;
    private ApplicationWindowContext? _context;
    private ApplicationToolboxProfile? _renderedProfile;
    private string _foregroundKey = "";
    private bool _busy, _disposed, _refreshQueued;
    public event Action? ForegroundApplicationChanged;
    public event Action<bool>? ConfigurationChanged;

    public ApplicationToolboxController(Func<IReadOnlyList<ApplicationToolboxProfile>> profiles, Action<ApplicationToolboxProfile> save,
        Func<ApplicationWindowContext, IReadOnlyList<ToolboxCommandOption>> commands, Func<string, ApplicationWindowContext, Task> execute,
        Func<ApplicationWindowContext, bool, Task<string?>> createWorkflow, Func<bool> suppressed, Action<string> error, Action<Window> prepareWindow)
    {
        _profiles = profiles; _save = save; _commands = commands; _execute = execute; _createWorkflow = createWorkflow;
        _suppressed = suppressed; _error = error; _prepareWindow = prepareWindow;
        prepareWindow(_window);
        _window.CommandClicked += id => _ = ExecuteAsync(id);
        _window.ConfigureRequested += () => _ = ConfigureAsync();
        _window.DragCompleted += SaveAnchor;
        _timer.Tick += (_, _) => Refresh(); _timer.Start();
        _foregroundCallback = (_, eventType, hwnd, objectId, childId, _, _) =>
        {
            if (_disposed || _refreshQueued || eventType == 0x800B && (hwnd != _context?.Handle || objectId != 0 || childId != 0)) return;
            _refreshQueued = true;
            _window.Dispatcher.BeginInvoke(new Action(() => { _refreshQueued = false; if (!_disposed) Refresh(); }));
        };
        _foregroundHook = SetWinEventHook(3, 3, IntPtr.Zero, _foregroundCallback, 0, 0, 0);
        _locationHook = SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, _foregroundCallback, 0, 0, 0);
    }

    public void Toggle()
    {
        if (_disposed || _busy) return;
        var context = ApplicationWindowReader.ReadForeground();
        if (context is null) { _error("Ative a janela do aplicativo para mostrar seu toolbox."); return; }
        var saved = _profiles().FirstOrDefault(profile => profile.ApplicationKey.Equals(context.ApplicationKey, StringComparison.OrdinalIgnoreCase));
        var next = saved?.Clone() ?? new ApplicationToolboxProfile { ApplicationKey = context.ApplicationKey, ApplicationName = context.ApplicationName, Enabled = false };
        next.Enabled = !next.Enabled;
        try { _save(next); Invalidate(); Refresh(); }
        catch (Exception exception) { _error("Não foi possível salvar o toolbox: " + exception.Message); }
    }

    public void Invalidate() => _renderedProfile = null;

    private void Refresh()
    {
        if (_disposed) return;
        var current = ApplicationWindowReader.ReadForeground();
        var key = current?.ApplicationKey ?? "";
        if (_foregroundKey != key) { _foregroundKey = key; ForegroundApplicationChanged?.Invoke(); }
        var profile = _profiles().FirstOrDefault(profile => !string.IsNullOrWhiteSpace(profile.ApplicationKey) && profile.ApplicationKey.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (current is null || !ApplicationToolboxPolicy.ShouldShow(profile, key, _busy || _suppressed(), true))
        { _window.Hide(); _renderedProfile = null; return; }
        if (_window.IsDragging && _context?.Handle == current.Handle) return;
        _context = current;
        if (!ReferenceEquals(_renderedProfile, profile)) { _window.Render(profile!, _commands(current)); _renderedProfile = profile; }
        if (!_window.IsVisible) { _window.Opacity = 0; _window.Show(); }
        var size = _window.ConstrainAndMeasure(current.Bounds);
        var position = ApplicationToolboxPolicy.Position(current.Bounds, current.WorkingArea, size, profile!.AnchorX, profile.AnchorY);
        if (!WorkflowWindowAutomation.TryGetBounds(_window.Handle, out var existing) || existing.Location != position || existing.Size != size)
            WorkflowWindowAutomation.MoveAndResize(_window.Handle, new Rectangle(position, size));
        _window.Opacity = 1;
    }

    private void SaveAnchor()
    {
        if (_context is null || !WorkflowWindowAutomation.TryGetBounds(_window.Handle, out var bounds)) return;
        var current = ApplicationWindowReader.Read(_context.Handle); if (current is null) return;
        var profile = _profiles().FirstOrDefault(profile => profile.ApplicationKey.Equals(current.ApplicationKey, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return;
        var next = profile.Clone(); var anchor = ApplicationToolboxPolicy.CaptureAnchor(current.Bounds, current.WorkingArea, bounds);
        next.AnchorX = anchor.X; next.AnchorY = anchor.Y; next.ButtonScale = _window.ButtonScale;
        try { _save(next); Invalidate(); } catch (Exception exception) { _error("Não foi possível salvar a posição do toolbox: " + exception.Message); }
    }

    private async Task ExecuteAsync(string id)
    {
        if (_busy || _context is null) return;
        var target = ApplicationWindowReader.ReadForeground();
        if (target?.Handle != _context.Handle) { Refresh(); return; }
        if (!_commands(target).Any(command => command.Id == id && command.Enabled)) { _error("Este comando não está disponível neste aplicativo."); return; }
        _busy = true; _window.Hide();
        try { await _execute(id, target); }
        catch (Exception exception) { _error("Falha ao executar o comando: " + exception.Message); }
        finally { _busy = false; Invalidate(); if (!_disposed) Refresh(); }
    }

    private async Task ConfigureAsync()
    {
        if (_busy || _context is null) return;
        var target = ApplicationWindowReader.ReadForeground(); if (target?.Handle != _context.Handle) { Refresh(); return; }
        var profile = _profiles().FirstOrDefault(profile => profile.ApplicationKey.Equals(target.ApplicationKey, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return;
        _busy = true; _window.Hide(); ConfigurationChanged?.Invoke(true);
        try
        {
            var settings = new ApplicationToolboxSettingsWindow(profile, _commands(target)); _prepareWindow(settings);
            if (settings.ShowDialog() != true) return;
            _save(settings.Draft);
            if (settings.CreateWorkflowRequested)
            {
                var commandId = await _createWorkflow(target, settings.RestrictNewWorkflow);
                if (commandId is not null)
                {
                    var updated = (_profiles().FirstOrDefault(candidate => candidate.ApplicationKey == target.ApplicationKey) ?? settings.Draft).Clone();
                    if (updated.Buttons.Count < ApplicationToolboxPolicy.MaximumButtons && updated.Buttons.All(button => button.CommandId != commandId))
                    { updated.Buttons.Add(new() { CommandId = commandId }); _save(updated); }
                    else _error("O workflow foi salvo. Remova um botão para adicioná-lo ao toolbox.");
                }
            }
            if (ApplicationWindowReader.Read(target.Handle) is not null) WorkflowWindowAutomation.Activate(target.Handle);
        }
        catch (Exception exception) { _error("Não foi possível configurar o toolbox: " + exception.Message); }
        finally { ConfigurationChanged?.Invoke(false); _busy = false; Invalidate(); if (!_disposed) Refresh(); }
    }

    public void Dispose()
    {
        if (_disposed) return; _disposed = true; _timer.Stop();
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        if (_locationHook != IntPtr.Zero) UnhookWinEvent(_locationHook);
        _window.Close();
    }
    private delegate void WinEventDelegate(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventDelegate callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
}
