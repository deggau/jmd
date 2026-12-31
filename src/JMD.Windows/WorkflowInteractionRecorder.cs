using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;
using System.Threading.Channels;
using System.Windows.Automation;
using JMD.Core;
using DrawingPoint = System.Drawing.Point;

namespace JMD.Windows;

/// <summary>Opt-in desktop recording. Hook callbacks only enqueue; UI Automation runs on an MTA worker.</summary>
public sealed class WorkflowInteractionRecorder : IDisposable
{
    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private readonly Channel<RawInteraction> _events = Channel.CreateBounded<RawInteraction>(new BoundedChannelOptions(2048)
        { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private IntPtr _keyboardHook, _mouseHook;
    private readonly CancellationTokenSource _cancellation = new();
    private volatile bool _paused = true;
    private volatile bool _disposed;
    private volatile bool _stopping;
    private Task? _worker;
    private int _generation;
    private IntPtr _observedWindow;
    private string _observedTitle = "";
    private readonly System.Threading.Timer _windowTimer;
    private readonly object _sync = new();
    private uint _lastLeftTime;
    private DrawingPoint _lastLeftPoint;
    private string _lastFocusedSelector = "";
    private string _lastFocusedValue = "";
    private AutomationElement? _lastFocusedElement;
    private IntPtr _lastFocusedWindow;
    private int _lastGeneration = -1;
    private readonly HashSet<uint> _shortcutKeysDown = [];
    private IntPtr _lastExternalWindow;
    private IntPtr _preparedWindow;
    private volatile bool _captureWindowLayout = true;
    public bool CaptureWindowLayout { get => _captureWindowLayout; set => _captureWindowLayout = value; }

    public event Action<WorkflowRecordingEvent>? Interaction;
    public event Action<string>? Notice;
    public bool IsPaused => _paused;
    public int Generation => Volatile.Read(ref _generation);

    public WorkflowInteractionRecorder()
    {
        _keyboardProc = KeyboardHook;
        _mouseProc = MouseHook;
        _windowTimer = new System.Threading.Timer(_ => ObserveWindow(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_keyboardHook != IntPtr.Zero) return;
        _keyboardHook = SetWindowsHookEx(13, _keyboardProc, GetModuleHandle(null), 0);
        if (_keyboardHook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        _mouseHook = SetWindowsHookEx(14, _mouseProc, GetModuleHandle(null), 0);
        if (_mouseHook == IntPtr.Zero) { UnhookWindowsHookEx(_keyboardHook); _keyboardHook = IntPtr.Zero; throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()); }
        _worker = Task.Run(ProcessEventsAsync);
        _windowTimer.Change(200, 200);
        SetPaused(false);
    }

    public void SetPaused(bool paused)
    {
        lock (_sync) { _paused = paused; _generation++; _observedWindow = IntPtr.Zero; _observedTitle = ""; _shortcutKeysDown.Clear(); }
    }

    private void ObserveWindow()
    {
        if (_paused || _disposed || _stopping) return;
        var window = GetForegroundWindow();
        if (!IsExternalWindow(window)) return;
        _lastExternalWindow = window;
        var title = ReadTitle(window);
        lock (_sync)
        {
            if (_paused || _disposed || _stopping || window == _observedWindow && title == _observedTitle) return;
            _observedWindow = window; _observedTitle = title;
            WorkflowWindowPreparation.TryCapture(window, out var layout);
            Enqueue(new("Window", window, title, default, 0, 0, ShortcutModifiers.None, _generation, 0, Layout: layout));
        }
    }

    private void Enqueue(RawInteraction item)
    {
        if (_disposed || _stopping) return;
        if (_events.Writer.TryWrite(item)) return;
        if (_stopping) return;
        SetPaused(true);
        Notice?.Invoke("Gravação pausada: o aplicativo respondeu lentamente. Revise as últimas etapas antes de continuar.");
    }

    private IntPtr KeyboardHook(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && !_paused && !_disposed && !_stopping)
        {
            var key = Marshal.PtrToStructure<KeyData>(data);
            var window = GetForegroundWindow();
            var kind = message.ToInt32();
            var modifiers = ReadModifiers();
            // A shortcut's key-up must never become a text event when Ctrl/Alt
            // was released first. This is common with OEM punctuation keys.
            lock (_sync)
            {
                if (kind is 0x0101 or 0x0105 && _shortcutKeysDown.Remove(key.VirtualKey))
                    return CallNextHookEx(IntPtr.Zero, code, message, data);
            }
            if ((key.Flags & 0x10) == 0 && IsExternalWindow(window) && !IsModifier(key.VirtualKey))
            {
                _lastExternalWindow = window;
                var textKey = IsTextKey(key.VirtualKey) || key.VirtualKey == 0x08;
                var paste = key.VirtualKey == 0x56 && modifiers == ShortcutModifiers.Control || key.VirtualKey == 0x2D && modifiers == ShortcutModifiers.Shift;
                var shortcut = !paste && ((modifiers & ~ShortcutModifiers.Shift) != ShortcutModifiers.None || !textKey && modifiers != ShortcutModifiers.None);
                if (paste) textKey = true;
                if (shortcut && kind is 0x0100 or 0x0104)
                    lock (_sync) _shortcutKeysDown.Add(key.VirtualKey);
                if ((kind is 0x0100 or 0x0104) && (shortcut || !textKey) || (kind is 0x0101 or 0x0105) && !shortcut && textKey)
                    Enqueue(new(shortcut ? "Shortcut" : textKey ? "Text" : "Key", window, ReadTitle(window), default,
                        key.VirtualKey, key.ScanCode, modifiers, _generation, key.Time, (GetKeyState(0x14) & 1) != 0));
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    private IntPtr MouseHook(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && !_paused && !_disposed && !_stopping && message.ToInt32() is 0x0201 or 0x0204 or 0x020A)
        {
            using var dpi = new WorkflowDpiScope();
            var mouse = Marshal.PtrToStructure<MouseData>(data);
            var window = GetAncestor(WindowFromPoint(mouse.Point), 2);
            if ((mouse.Flags & 0x03) == 0 && IsExternalWindow(window))
            {
                _lastExternalWindow = window;
                var kind = message.ToInt32() switch { 0x0204 => "RightClick", 0x020A => (short)(mouse.Data >> 16) > 0 ? "ScrollUp" : "ScrollDown", _ => "LeftClick" };
                if (kind == "LeftClick")
                {
                    if (_lastLeftTime != 0 && unchecked(mouse.Time - _lastLeftTime) <= GetDoubleClickTime() &&
                        Math.Abs(mouse.Point.X - _lastLeftPoint.X) <= 4 && Math.Abs(mouse.Point.Y - _lastLeftPoint.Y) <= 4) kind = "DoubleClick";
                    _lastLeftTime = kind == "DoubleClick" ? 0 : mouse.Time; _lastLeftPoint = mouse.Point;
                }
                if (WorkflowWindowAutomation.TryGetBounds(window, out var bounds))
                {
                    WorkflowWindowPreparation.TryCapture(window, out var layout);
                    Enqueue(new(kind, window, ReadTitle(window), mouse.Point, 0, 0, ShortcutModifiers.None, _generation, mouse.Time,
                        RelativePoint: WorkflowRelativePoint.FromScreenPoint(mouse.Point, bounds), Layout: layout));
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    private async Task ProcessEventsAsync()
    {
        try
        {
            await foreach (var item in _events.Reader.ReadAllAsync(_cancellation.Token))
            {
                if (_disposed || _paused || item.Generation != _generation) continue;
                try
                {
                    var window = WorkflowWindowAutomation.FindWindowByHandle(item.Window);
                    if (window is null) continue;
                    var target = string.IsNullOrWhiteSpace(item.Title) ? $"process:{window.ProcessName}" : item.Title;
                    if (_lastGeneration != item.Generation) { _lastGeneration = item.Generation; _lastFocusedSelector = ""; _lastFocusedValue = ""; _lastFocusedElement = null; _preparedWindow = IntPtr.Zero; }
                    if (!CaptureWindowLayout) _preparedWindow = IntPtr.Zero;
                    else if (_preparedWindow != item.Window)
                    {
                        var layout = item.Layout;
                        if (layout is null) WorkflowWindowPreparation.TryCapture(item.Window, out layout);
                        if (layout is not null)
                        {
                            Emit(item, target, new("WaitWindow", target));
                            Emit(item, target, PreparationStep(target, layout));
                            _preparedWindow = item.Window;
                        }
                    }
                    if (item.Kind == "Window") { Emit(item, target, new("WaitWindow", target)); continue; }
                    if (item.Kind is "Text" or "Shortcut" or "Key")
                    {
                        var focused = AutomationElement.FocusedElement;
                        if (GetForegroundWindow() != item.Window || focused?.Current.ProcessId != window.ProcessId)
                            focused = item.Kind == "Text" && _lastFocusedWindow == item.Window ? _lastFocusedElement : null;
                        if (focused?.Current.IsPassword == true) { Emit(item, target, new("Type", ""), sensitive: true); continue; }
                        if (item.Kind == "Text")
                        {
                            if (focused is null) { Notice?.Invoke("Um campo não expôs seu texto. Revise a etapa ou insira o texto pelo overlay."); continue; }
                            _lastFocusedElement = focused; _lastFocusedWindow = item.Window;
                            var identifier = UniqueIdentifier(focused, item.Window);
                            if (identifier.Length > 0 && focused.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && !((ValuePattern)pattern).Current.IsReadOnly)
                            {
                                var value = ((ValuePattern)pattern).Current.Value;
                                // Ignore pure modifier/navigation keys and unchanged snapshots.
                                if (identifier != _lastFocusedSelector || value != _lastFocusedValue)
                                {
                                    _lastFocusedSelector = identifier; _lastFocusedValue = value;
                                    Emit(item, target, new("SetControlValue", identifier, value));
                                }
                                continue;
                            }
                            var text = TranslateKey(item);
                            if (text.Length > 0) Emit(item, target, new("Type", text));
                            else if (item.VirtualKey == 0x08) Emit(item, target, new("Key", "Back"));
                            continue;
                        }
                        _lastFocusedSelector = "";
                        _lastFocusedElement = null;
                        var keyName = System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)item.VirtualKey).ToString();
                        var valueToRecord = item.Kind == "Shortcut"
                            ? new ShortcutBinding(item.Modifiers, (int)item.VirtualKey).ToString() : keyName;
                        Emit(item, target, new(item.Kind == "Shortcut" ? "Shortcut" : "Key", valueToRecord));
                        continue;
                    }
                    _lastFocusedSelector = "";
                    _lastFocusedElement = null;
                    if (item.Kind == "DoubleClick" && window.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                        ExplorerWorkflowCapture.TryGetSingleSelectedPath(item.Window) is { } openedPath)
                    {
                        var command = Directory.Exists(openedPath) ? $"explorer.exe \"{openedPath}\"" : $"\"{openedPath}\"";
                        Emit(item, target, new("OpenProgram", command, ReplacesPreviousClick: true));
                        continue;
                    }
                    if (item.RelativePoint is not { } point) continue;
                    var element = AutomationElement.FromPoint(new System.Windows.Point(item.Point.X, item.Point.Y));
                    if (element?.Current.ProcessId != window.ProcessId) element = null;
                    if (element is not null && element.Current.IsPassword) { Emit(item, target, new("Click", ""), sensitive: true); continue; }
                    var selector = element is null ? "" : UniqueIdentifier(element, item.Window);
                    // The session replaces the first click with a physical double click
                    // when Windows reports the matching second click.
                    if (item.Kind == "LeftClick" && element is not null && selector.Length > 0 &&
                        (element.Current.ControlType == ControlType.Edit || element.Current.ControlType == ControlType.Document) && element.Current.IsKeyboardFocusable)
                    {
                        _lastFocusedElement = element; _lastFocusedWindow = item.Window;
                        Emit(item, target, new("Focus", selector));
                    }
                    else if (item.Kind == "LeftClick" && element is not null && selector.Length > 0 &&
                        (element.TryGetCurrentPattern(InvokePattern.Pattern, out _) || element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _) || element.TryGetCurrentPattern(TogglePattern.Pattern, out _)))
                        Emit(item, target, new("ClickControl", selector));
                    else Emit(item, target, new("Click", point.ToString(), MouseAction: item.Kind));
                }
                catch (Exception exception) when (exception is ElementNotAvailableException or InvalidOperationException or COMException or UnauthorizedAccessException or ArgumentException)
                {
                    Notice?.Invoke("Não foi possível identificar uma interação. Use os botões de apoio para inserir a etapa manualmente.");
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void Emit(RawInteraction item, string window, WorkflowRecordedStep step, bool sensitive = false)
    {
        if (!_paused && !_disposed && item.Generation == _generation) Interaction?.Invoke(new(window, step, sensitive, item.Generation));
    }

    public bool TryCaptureWindowPreparation(out WorkflowRecordingEvent? interaction)
    {
        interaction = null;
        var window = _lastExternalWindow;
        if (!IsExternalWindow(window) || !WorkflowWindowPreparation.TryCapture(window, out var layout) || layout is null) return false;
        var details = WorkflowWindowAutomation.FindWindowByHandle(window);
        if (details is null) return false;
        var target = ReadTitle(window);
        if (target.Length == 0) target = $"process:{details.ProcessName}";
        interaction = new(target, PreparationStep(target, layout));
        return true;
    }

    private static WorkflowRecordedStep PreparationStep(string target, WorkflowWindowLayout layout)
        => new("PrepareWindow", target, WindowBounds: layout.Bounds, MonitorDeviceName: layout.MonitorDeviceName,
            CapturedMonitorBounds: layout.MonitorBounds, WindowState: layout.State);

    private static string UniqueIdentifier(AutomationElement element, IntPtr window)
    {
        var current = element.Current;
        if (current.IsPassword) return "";
        var root = AutomationElement.FromHandle(window);
        if (!string.IsNullOrWhiteSpace(current.AutomationId) && root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, current.AutomationId, PropertyConditionFlags.IgnoreCase)).Count == 1)
            return $"id:{current.AutomationId}";
        if (!string.IsNullOrWhiteSpace(current.Name) && current.Name.Length <= 250 && root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, current.Name, PropertyConditionFlags.IgnoreCase)).Count == 1)
            return $"name:{current.Name}";
        return "";
    }

    private static string TranslateKey(RawInteraction item)
    {
        if (item.VirtualKey == 0x08) return "";
        var state = new byte[256];
        if (item.Modifiers.HasFlag(ShortcutModifiers.Shift)) state[0x10] = 0x80;
        state[0x14] = item.CapsLock ? (byte)1 : (byte)0;
        var thread = GetWindowThreadProcessId(item.Window, out _);
        var text = new StringBuilder(8);
        var count = ToUnicodeEx(item.VirtualKey, item.ScanCode, state, text, text.Capacity, 4, GetKeyboardLayout(thread));
        return count > 0 ? text.ToString(0, Math.Min(count, text.Length)) : "";
    }

    private static bool IsExternalWindow(IntPtr window) => window != IntPtr.Zero && GetWindowThreadProcessId(window, out var process) != 0 && process != Environment.ProcessId;
    private static string ReadTitle(IntPtr window) { var title = new StringBuilder(512); GetWindowText(window, title, title.Capacity); return title.ToString(); }
    private static bool IsTextKey(uint key) => key == 0x20 || key is >= 0x30 and <= 0x5A || key is >= 0x60 and <= 0x6F || key is >= 0xBA and <= 0xE2;
    private static bool IsModifier(uint key) => key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
    private static ShortcutModifiers ReadModifiers() => (Down(0x11) ? ShortcutModifiers.Control : ShortcutModifiers.None) | (Down(0x12) ? ShortcutModifiers.Alt : ShortcutModifiers.None) | (Down(0x10) ? ShortcutModifiers.Shift : ShortcutModifiers.None) | (Down(0x5B) || Down(0x5C) ? ShortcutModifiers.Windows : ShortcutModifiers.None);
    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    public async Task FinishAsync()
    {
        _stopping = true;
        _windowTimer.Change(Timeout.Infinite, Timeout.Infinite);
        if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = _mouseHook = IntPtr.Zero;
        _events.Writer.TryComplete();
        if (_worker is not null) await _worker.WaitAsync(TimeSpan.FromSeconds(3));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _paused = true;
        if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = _mouseHook = IntPtr.Zero;
        _windowTimer.Dispose(); _events.Writer.TryComplete(); _cancellation.Cancel();
        _cancellation.Dispose();
    }

    private sealed record RawInteraction(string Kind, IntPtr Window, string Title, DrawingPoint Point, uint VirtualKey, uint ScanCode, ShortcutModifiers Modifiers, int Generation, uint Time, bool CapsLock = false, WorkflowRelativePoint? RelativePoint = null, WorkflowWindowLayout? Layout = null);
    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] private struct KeyData { public uint VirtualKey, ScanCode, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseData { public DrawingPoint Point; public uint Data, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? module);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(DrawingPoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, StringBuilder buffer, int capacity, uint flags, IntPtr layout);
}
