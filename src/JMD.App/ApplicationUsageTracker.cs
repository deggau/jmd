using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using JMD.Core;
using Microsoft.Data.Sqlite;

namespace JMD.App;

internal sealed record ApplicationUsageSession(
    string Id, string SessionId, DateTimeOffset StartedAt, DateTimeOffset EndedAt, string ProcessName, string WindowTitle, string BrowserSite,
    long ActiveSeconds, long IdleSeconds, long LeftClicks, long DoubleClicks, long RightClicks,
    long Shortcuts, long TypedKeys, long Scrolls);

internal sealed record ApplicationAudioUsageSession(
    string Id, DateTimeOffset StartedAt, DateTimeOffset EndedAt, string ProcessName, string Direction, long ActiveSeconds, string Site = "");

internal sealed record ApplicationUsageSummary(
    string ProcessName, string WindowTitle, long Sessions, long ActiveSeconds, long IdleSeconds,
    long LeftClicks, long DoubleClicks, long RightClicks, long Shortcuts, long TypedKeys, long Scrolls);

internal sealed class ApplicationUsageStore
{
    private readonly string _connectionString;

    public ApplicationUsageStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = true }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=NORMAL;
            CREATE TABLE IF NOT EXISTS app_usage_segments (
                id TEXT PRIMARY KEY,
                session_id TEXT NOT NULL,
                started_utc TEXT NOT NULL,
                ended_utc TEXT NOT NULL,
                process_name TEXT NOT NULL,
                window_title TEXT NOT NULL,
                active_seconds INTEGER NOT NULL,
                idle_seconds INTEGER NOT NULL,
                left_clicks INTEGER NOT NULL,
                double_clicks INTEGER NOT NULL,
                right_clicks INTEGER NOT NULL,
                shortcuts INTEGER NOT NULL,
                typed_keys INTEGER NOT NULL,
                scrolls INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS idx_app_usage_started ON app_usage_segments(started_utc);
            CREATE TABLE IF NOT EXISTS app_audio_usage_segments (
                id TEXT PRIMARY KEY,
                started_utc TEXT NOT NULL,
                ended_utc TEXT NOT NULL,
                process_name TEXT NOT NULL,
                direction TEXT NOT NULL,
                active_seconds INTEGER NOT NULL,
                site TEXT NOT NULL DEFAULT ''
            );
            CREATE INDEX IF NOT EXISTS idx_app_audio_usage_started ON app_audio_usage_segments(started_utc);
            """;
        command.ExecuteNonQuery();
        try
        {
            using var migration = connection.CreateCommand();
            migration.CommandText = "ALTER TABLE app_usage_segments ADD COLUMN browser_site TEXT NOT NULL DEFAULT '';";
            migration.ExecuteNonQuery();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase)) { }
        try
        {
            using var migration = connection.CreateCommand();
            migration.CommandText = "ALTER TABLE app_audio_usage_segments ADD COLUMN site TEXT NOT NULL DEFAULT '';";
            migration.ExecuteNonQuery();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase)) { }
        try
        {
            using var migration = connection.CreateCommand();
            migration.CommandText = "ALTER TABLE app_usage_segments ADD COLUMN scrolls INTEGER NOT NULL DEFAULT 0;";
            migration.ExecuteNonQuery();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase)) { }
    }

    public void Save(ApplicationUsageSession session)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO app_usage_segments (id, session_id, started_utc, ended_utc, process_name, window_title, browser_site,
                active_seconds, idle_seconds, left_clicks, double_clicks, right_clicks, shortcuts, typed_keys, scrolls)
            VALUES ($id, $session, $started, $ended, $process, $title, $site, $active, $idle, $left, $double, $right, $shortcuts, $typed, $scrolls);
            """;
        command.Parameters.AddWithValue("$id", session.Id);
        command.Parameters.AddWithValue("$session", session.SessionId);
        command.Parameters.AddWithValue("$started", session.StartedAt.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$ended", session.EndedAt.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$process", session.ProcessName);
        command.Parameters.AddWithValue("$title", session.WindowTitle);
        command.Parameters.AddWithValue("$site", session.BrowserSite);
        command.Parameters.AddWithValue("$active", session.ActiveSeconds);
        command.Parameters.AddWithValue("$idle", session.IdleSeconds);
        command.Parameters.AddWithValue("$left", session.LeftClicks);
        command.Parameters.AddWithValue("$double", session.DoubleClicks);
        command.Parameters.AddWithValue("$right", session.RightClicks);
        command.Parameters.AddWithValue("$shortcuts", session.Shortcuts);
        command.Parameters.AddWithValue("$typed", session.TypedKeys);
        command.Parameters.AddWithValue("$scrolls", session.Scrolls);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<ApplicationUsageSummary> GetSummary(DateTimeOffset start, DateTimeOffset end)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT process_name, window_title, COUNT(DISTINCT session_id),
                   SUM(active_seconds), SUM(idle_seconds), SUM(left_clicks), SUM(double_clicks),
                   SUM(right_clicks), SUM(shortcuts), SUM(typed_keys), SUM(scrolls)
            FROM app_usage_segments
            WHERE started_utc < $end AND ended_utc >= $start
            GROUP BY process_name, window_title
            ORDER BY SUM(active_seconds) DESC, process_name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$start", start.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$end", end.UtcDateTime.ToString("O"));
        using var reader = command.ExecuteReader();
        var results = new List<ApplicationUsageSummary>();
        while (reader.Read())
            results.Add(new ApplicationUsageSummary(reader.GetString(0), reader.GetString(1), reader.GetInt64(2),
                reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6),
                reader.GetInt64(7), reader.GetInt64(8), reader.GetInt64(9), reader.GetInt64(10)));
        return results;
    }

    public IReadOnlyList<ApplicationUsageSession> GetSegments(DateTimeOffset start, DateTimeOffset end)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, session_id, started_utc, ended_utc, process_name, window_title, browser_site, active_seconds,
                   idle_seconds, left_clicks, double_clicks, right_clicks, shortcuts, typed_keys, scrolls
            FROM app_usage_segments
            WHERE started_utc < $end AND ended_utc >= $start
            ORDER BY started_utc;
            """;
        command.Parameters.AddWithValue("$start", start.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$end", end.UtcDateTime.ToString("O"));
        using var reader = command.ExecuteReader();
        var results = new List<ApplicationUsageSession>();
        while (reader.Read())
            results.Add(new ApplicationUsageSession(reader.GetString(0), reader.GetString(1),
                DateTimeOffset.Parse(reader.GetString(2), System.Globalization.CultureInfo.InvariantCulture),
                DateTimeOffset.Parse(reader.GetString(3), System.Globalization.CultureInfo.InvariantCulture),
                reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetInt64(7), reader.GetInt64(8),
                reader.GetInt64(9), reader.GetInt64(10), reader.GetInt64(11), reader.GetInt64(12), reader.GetInt64(13), reader.GetInt64(14)));
        return results;
    }

    public void SaveAudioSession(ApplicationAudioUsageSession session)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO app_audio_usage_segments (id, started_utc, ended_utc, process_name, direction, active_seconds, site) VALUES ($id, $started, $ended, $process, $direction, $active, $site);";
        command.Parameters.AddWithValue("$id", session.Id);
        command.Parameters.AddWithValue("$started", session.StartedAt.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$ended", session.EndedAt.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$process", session.ProcessName);
        command.Parameters.AddWithValue("$direction", session.Direction);
        command.Parameters.AddWithValue("$active", session.ActiveSeconds);
        command.Parameters.AddWithValue("$site", session.Site);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<ApplicationAudioUsageSession> GetAudioSegments(DateTimeOffset start, DateTimeOffset end)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, started_utc, ended_utc, process_name, direction, active_seconds, site FROM app_audio_usage_segments WHERE started_utc < $end AND ended_utc >= $start ORDER BY started_utc;";
        command.Parameters.AddWithValue("$start", start.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$end", end.UtcDateTime.ToString("O"));
        using var reader = command.ExecuteReader();
        var results = new List<ApplicationAudioUsageSession>();
        while (reader.Read())
            results.Add(new ApplicationAudioUsageSession(reader.GetString(0),
                DateTimeOffset.Parse(reader.GetString(1), System.Globalization.CultureInfo.InvariantCulture),
                DateTimeOffset.Parse(reader.GetString(2), System.Globalization.CultureInfo.InvariantCulture),
                reader.GetString(3), reader.GetString(4), reader.GetInt64(5), reader.GetString(6)));
        return results;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}

internal sealed class ApplicationUsageTracker : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyUp = 0x0105;
    private const int WmLeftButtonDown = 0x0201;
    private const int WmRightButtonDown = 0x0204;
    private const int WmLeftButtonDoubleClick = 0x0203;
    private const int IdleThresholdMilliseconds = 60_000;

    private readonly ApplicationUsageStore _store;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly LowLevelKeyboardProc _keyboardProc;
    private readonly LowLevelMouseProc _mouseProc;
    private readonly HashSet<uint> _downKeys = [];
    private readonly Channel<ApplicationUsageSession> _writeQueue = Channel.CreateUnbounded<ApplicationUsageSession>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly object _writeSync = new();
    private readonly Task _writeWorker;
    private TaskCompletionSource _writesCompleted = CompletedSource();
    private int _pendingWrites;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private Session? _session;
    private DateTimeOffset _lastSampleAt;
    private DateTimeOffset _lastPersistedAt;
    private uint _lastLeftClickTime;
    private NativePoint _lastLeftClickPoint;
    private bool _disposed;

    public ApplicationUsageTracker(ApplicationUsageStore store)
    {
        _store = store;
        _keyboardProc = KeyboardHook;
        _mouseProc = MouseHook;
        _timer.Tick += (_, _) => SampleForeground();
        _writeWorker = Task.Run(WriteLoopAsync);
    }

    public void Start()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ApplicationUsageTracker));
        if (_keyboardHook != IntPtr.Zero) return;
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, GetModuleHandle(null), 0);
        if (_keyboardHook == IntPtr.Zero) throw new InvalidOperationException("Não foi possível iniciar a contagem de interações do teclado.");
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, GetModuleHandle(null), 0);
        if (_mouseHook == IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
            throw new InvalidOperationException("Não foi possível iniciar a contagem de interações do mouse.");
        }
        _lastSampleAt = DateTimeOffset.Now;
        _timer.Start();
        SampleForeground();
    }

    public void Stop()
    {
        _timer.Stop();
        PersistCurrent();
        _session = null;
        if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = IntPtr.Zero;
        _mouseHook = IntPtr.Zero;
        _downKeys.Clear();
    }

    private void SampleForeground()
    {
        if (_keyboardHook == IntPtr.Zero) return;
        var now = DateTimeOffset.Now;
        var foreground = GetForegroundWindow();
        GetWindowThreadProcessId(foreground, out var processId);
        var elapsed = Math.Clamp((long)(now - _lastSampleAt).TotalSeconds, 0, 5);
        var longGap = (now - _lastSampleAt).TotalSeconds > 3;
        if (longGap)
        {
            // The UI timer stops while Windows sleeps. Close the previous interval without
            // crediting suspended time to the application that was focused before sleep.
            PersistCurrent();
            _session = null;
        }
        _lastSampleAt = now;

        if (processId == 0 || foreground == IntPtr.Zero)
        {
            PersistCurrent();
            _session = null;
            return;
        }

        var title = _session?.ProcessId == processId && _session.WindowHandle == foreground && IsBrowser(_session.ProcessName) ? GetTitle(foreground) : null;
        if (_session?.ProcessId != processId || _session.WindowHandle != foreground || title is not null && !string.Equals(title, _session.WindowTitle, StringComparison.Ordinal))
        {
            PersistCurrent();
            _session = CreateSession(processId, foreground, now);
        }

        if (_session is null) return;
        var input = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        var isIdle = GetLastInputInfo(ref input) && unchecked((uint)Environment.TickCount - input.TickCount) >= IdleThresholdMilliseconds;
        if (!longGap)
        {
            if (isIdle) _session.IdleSeconds += elapsed;
            else _session.ActiveSeconds += elapsed;
        }
        _session.EndedAt = now;
        if ((now - _lastPersistedAt).TotalSeconds >= 15)
        {
            PersistCurrent();
            _lastPersistedAt = now;
        }
    }

    private static Session CreateSession(uint processId, IntPtr foreground, DateTimeOffset now)
    {
        string processName = "Aplicativo desconhecido";
        try
        {
            using var process = Process.GetProcessById((int)processId);
            processName = process.ProcessName;
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        var title = GetTitle(foreground);
        return new Session(Guid.NewGuid().ToString("N"), processId, foreground, now, processName, title, IsBrowser(processName) ? GetBrowserSite(foreground) : string.Empty);
    }

    private static bool IsBrowser(string processName) => processName.Equals("chrome", StringComparison.OrdinalIgnoreCase) || processName.Equals("msedge", StringComparison.OrdinalIgnoreCase) || processName.Equals("firefox", StringComparison.OrdinalIgnoreCase) || processName.Equals("brave", StringComparison.OrdinalIgnoreCase);

    private static string GetBrowserSite(IntPtr window)
    {
        try
        {
            var root = AutomationElement.FromHandle(window);
            var fields = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            foreach (AutomationElement field in fields)
            {
                var id = field.Current.AutomationId;
                if (!id.Contains("address", StringComparison.OrdinalIgnoreCase) && !id.Contains("omnibox", StringComparison.OrdinalIgnoreCase) && !id.Contains("url", StringComparison.OrdinalIgnoreCase)) continue;
                if (!field.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) || pattern is not ValuePattern valuePattern) continue;
                var text = valuePattern.Current.Value?.Trim();
                if (string.IsNullOrWhiteSpace(text)) return string.Empty;
                if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
                return Uri.TryCreate(text, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host) ? uri.Host.ToLowerInvariant() : string.Empty;
            }
        }
        catch (ElementNotAvailableException) { }
        catch (InvalidOperationException) { }
        catch (UnauthorizedAccessException) { }
        return string.Empty;
    }

    private void PersistCurrent()
    {
        if (_session is not { } session) return;
        if (!session.HasSegmentData) return;
        lock (_writeSync)
        {
            if (_pendingWrites == 0) _writesCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingWrites++;
            if (!_writeQueue.Writer.TryWrite(session.ToRecord()))
            {
                _pendingWrites--;
                if (_pendingWrites == 0) _writesCompleted.TrySetResult();
                return;
            }
            session.ResetSegment();
        }
    }

    private async Task WriteLoopAsync()
    {
        await foreach (var record in _writeQueue.Reader.ReadAllAsync())
        {
            Exception? lastError = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    _store.Save(record);
                    lastError = null;
                    break;
                }
                catch (Exception exception)
                {
                    lastError = exception;
                    if (attempt < 2) await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1)));
                }
            }
            if (lastError is not null) CriticalErrorLog.Write("Ao salvar atividade de aplicativos", lastError);
            lock (_writeSync)
            {
                _pendingWrites--;
                if (_pendingWrites == 0) _writesCompleted.TrySetResult();
            }
        }
    }

    private static TaskCompletionSource CompletedSource()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();
        return source;
    }

    public async Task FlushAsync()
    {
        PersistCurrent();
        Task completed;
        lock (_writeSync) completed = _writesCompleted.Task;
        await completed.WaitAsync(TimeSpan.FromSeconds(3));
    }

    private IntPtr KeyboardHook(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var kind = message.ToInt32();
            var keyData = Marshal.PtrToStructure<KeyboardHookData>(data);
            if ((keyData.Flags & 0x10) != 0) return CallNextHookEx(_keyboardHook, code, message, data);
            var key = keyData.VirtualKey;
            if (kind is WmKeyDown or WmSysKeyDown)
            {
                var firstDown = _downKeys.Add(key);
                if (firstDown && _session is { } session && !IsModifier(key) && (IsTextKey(key) || HasCommandModifierDown()) && GetForegroundProcessId() == session.ProcessId)
                {
                    if (HasCommandModifierDown()) session.Shortcuts++;
                    else if (IsTextKey(key)) session.TypedKeys++;
                }
            }
            else if (kind is WmKeyUp or WmSysKeyUp) _downKeys.Remove(key);
        }
        return CallNextHookEx(_keyboardHook, code, message, data);
    }

    private IntPtr MouseHook(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var kind = message.ToInt32();
            if (_session is { } session && GetForegroundProcessId() == session.ProcessId)
            {
                var info = Marshal.PtrToStructure<MouseHookData>(data);
                if ((info.Flags & 0x03) == 0 && ApplicationUsageReportPolicy.IsMouseScrollMessage(kind))
                    session.Scrolls++;
                else if ((info.Flags & 0x03) == 0 && kind is WmLeftButtonDown or WmLeftButtonDoubleClick or WmRightButtonDown)
                {
                    if (kind == WmRightButtonDown) session.RightClicks++;
                    else
                    {
                        session.LeftClicks++;
                        if (kind == WmLeftButtonDoubleClick) session.DoubleClicks++;
                        else
                        {
                            if (_lastLeftClickTime != 0 && unchecked(info.Time - _lastLeftClickTime) <= GetDoubleClickTime() &&
                                Math.Abs(info.Point.X - _lastLeftClickPoint.X) <= 4 && Math.Abs(info.Point.Y - _lastLeftClickPoint.Y) <= 4)
                                session.DoubleClicks++;
                            _lastLeftClickTime = info.Time;
                            _lastLeftClickPoint = info.Point;
                        }
                    }
                }
            }
        }
        return CallNextHookEx(_mouseHook, code, message, data);
    }

    private static bool IsTextKey(uint key) => key == 0x20 || key is >= 0x30 and <= 0x5A || key is >= 0x60 and <= 0x6F || key is >= 0xBA and <= 0xC0 || key is >= 0xDB and <= 0xDF;
    private static bool IsModifier(uint key) => key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
    private bool HasCommandModifierDown() => _downKeys.Any(key => key is 0x11 or 0x12 or 0x5B or 0x5C or 0xA2 or 0xA3 or 0xA4 or 0xA5);

    private static uint GetForegroundProcessId()
    {
        var foreground = GetForegroundWindow();
        GetWindowThreadProcessId(foreground, out var processId);
        return processId;
    }

    private static string GetTitle(IntPtr window)
    {
        var titleLength = GetWindowTextLength(window);
        if (titleLength <= 0) return string.Empty;
        var title = new StringBuilder(Math.Min(titleLength + 1, 1024));
        _ = GetWindowText(window, title, title.Capacity);
        return title.ToString();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _writeQueue.Writer.TryComplete();
        try { _writeWorker.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { }
        _disposed = true;
    }

    private sealed class Session(string id, uint processId, IntPtr windowHandle, DateTimeOffset startedAt, string processName, string windowTitle, string browserSite)
    {
        public string Id { get; } = id;
        public uint ProcessId { get; } = processId;
        public IntPtr WindowHandle { get; } = windowHandle;
        public DateTimeOffset StartedAt { get; } = startedAt;
        public DateTimeOffset SegmentStartedAt { get; set; } = startedAt;
        public DateTimeOffset EndedAt { get; set; } = startedAt;
        public string ProcessName { get; } = processName;
        public string WindowTitle { get; } = windowTitle;
        public string BrowserSite { get; } = browserSite;
        public long ActiveSeconds, IdleSeconds, LeftClicks, DoubleClicks, RightClicks, Shortcuts, TypedKeys, Scrolls;
        private long SegmentNumber;
        public bool HasSegmentData => EndedAt > SegmentStartedAt || ActiveSeconds + IdleSeconds + LeftClicks + DoubleClicks + RightClicks + Shortcuts + TypedKeys + Scrolls > 0;
        public ApplicationUsageSession ToRecord()
        {
            return new ApplicationUsageSession($"{Id}:{Interlocked.Increment(ref SegmentNumber)}", Id, SegmentStartedAt, EndedAt, ProcessName, WindowTitle, BrowserSite,
                ActiveSeconds, IdleSeconds, LeftClicks, DoubleClicks, RightClicks, Shortcuts, TypedKeys, Scrolls);
        }

        public void ResetSegment()
        {
            SegmentStartedAt = EndedAt;
            ActiveSeconds = IdleSeconds = LeftClicks = DoubleClicks = RightClicks = Shortcuts = TypedKeys = Scrolls = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct KeyboardHookData { public uint VirtualKey, ScanCode, Flags, Time; public UIntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseHookData { public NativePoint Point; public uint MouseData, Flags, Time; public UIntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct LastInputInfo { public uint Size, TickCount; }
    private delegate IntPtr LowLevelKeyboardProc(int code, IntPtr message, IntPtr data);
    private delegate IntPtr LowLevelMouseProc(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? moduleName);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
}
