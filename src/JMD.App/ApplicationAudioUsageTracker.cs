using System.Diagnostics;
using System.IO;
using NAudio.CoreAudioApi;

namespace JMD.App;

/// <summary>Stores only whether an application's audio session has a measurable signal; no audio is captured.</summary>
internal sealed class ApplicationAudioUsageTracker : IDisposable
{
    private const float MinimumPeak = 0.002f;
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaximumCreditedGap = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PersistInterval = TimeSpan.FromSeconds(15);
    private readonly ApplicationUsageStore _store;
    private readonly object _sync = new();
    private CancellationTokenSource? _cancellation;
    private Task? _worker;
    private bool _disposed;

    public ApplicationAudioUsageTracker(ApplicationUsageStore store) => _store = store;

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ApplicationAudioUsageTracker));
            if (_worker is { IsCompleted: false }) return;
            _cancellation?.Dispose();
            _cancellation = new CancellationTokenSource();
            _worker = Task.Run(() => SampleLoopAsync(_cancellation.Token));
        }
    }

    public void Stop()
    {
        Task? worker;
        lock (_sync)
        {
            _cancellation?.Cancel();
            worker = _worker;
            _worker = null;
        }
        try { worker?.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { }
    }

    private async Task SampleLoopAsync(CancellationToken cancellationToken)
    {
        var current = new Dictionary<string, AudioAccumulator>(StringComparer.OrdinalIgnoreCase);
        var lastSample = DateTimeOffset.Now;
        while (!cancellationToken.IsCancellationRequested)
        {
            var now = DateTimeOffset.Now;
            var elapsed = now - lastSample;
            lastSample = now;
            if (elapsed > MaximumCreditedGap) elapsed = MaximumCreditedGap;
            Dictionary<string, (string ProcessName, string Direction)> active;
            try { active = ReadActiveAudioProcesses(); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                active = new Dictionary<string, (string ProcessName, string Direction)>(StringComparer.OrdinalIgnoreCase);
            }

            foreach (var pair in current.ToArray())
            {
                if (!active.ContainsKey(pair.Key))
                {
                    Save(pair.Value, now);
                    current.Remove(pair.Key);
                    continue;
                }

                pair.Value.ActiveTicks += Math.Max(0, elapsed.Ticks);
                pair.Value.EndedAt = now;
                if (now - pair.Value.LastPersistedAt >= PersistInterval)
                {
                    Save(pair.Value, now);
                    pair.Value.StartedAt = now;
                    pair.Value.ActiveTicks = 0;
                    pair.Value.LastPersistedAt = now;
                }
            }

            foreach (var pair in active)
            {
                if (current.ContainsKey(pair.Key)) continue;
                current[pair.Key] = new AudioAccumulator(pair.Value.ProcessName, pair.Value.Direction, now);
            }

            try { await Task.Delay(SampleInterval, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }

        var stoppedAt = DateTimeOffset.Now;
        foreach (var accumulator in current.Values) Save(accumulator, stoppedAt);
    }

    private static Dictionary<string, (string ProcessName, string Direction)> ReadActiveAudioProcesses()
    {
        var active = new Dictionary<string, (string ProcessName, string Direction)>(StringComparer.OrdinalIgnoreCase);
        using var devices = new MMDeviceEnumerator();
        ReadDirection(DataFlow.Render, "Saída");
        ReadDirection(DataFlow.Capture, "Entrada");
        return active;

        void ReadDirection(DataFlow flow, string direction)
        {
            MMDeviceCollection endpoints;
            try { endpoints = devices.EnumerateAudioEndPoints(flow, DeviceState.Active); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { return; }

            for (var endpointIndex = 0; endpointIndex < endpoints.Count; endpointIndex++)
            {
                using var endpoint = endpoints[endpointIndex];
                SessionCollection sessions;
                try { sessions = endpoint.AudioSessionManager.Sessions; }
                catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { continue; }

                for (var sessionIndex = 0; sessionIndex < sessions.Count; sessionIndex++)
                {
                    using var session = sessions[sessionIndex];
                    try
                    {
                        if (session.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive) continue;
                        if (flow == DataFlow.Render && session.AudioMeterInformation.MasterPeakValue < MinimumPeak) continue;
                        var processId = session.GetProcessID;
                        if (processId == 0 || processId == Environment.ProcessId) continue;
                        string processName;
                        try
                        {
                            using var process = Process.GetProcessById((int)processId);
                            processName = process.ProcessName;
                        }
                        catch (ArgumentException) { continue; }
                        catch (InvalidOperationException) { continue; }
                        var key = $"{processId}:{direction}";
                        active[key] = (processName, direction);
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or NotSupportedException or ArgumentException) { }
                }
            }
        }
    }

    private void Save(AudioAccumulator accumulator, DateTimeOffset endedAt)
    {
        var activeSeconds = accumulator.ActiveTicks / TimeSpan.TicksPerSecond;
        if (activeSeconds <= 0) return;
        try
        {
            _store.SaveAudioSession(new ApplicationAudioUsageSession(Guid.NewGuid().ToString("N"), accumulator.StartedAt,
                endedAt, accumulator.ProcessName, accumulator.Direction, activeSeconds));
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
        catch (IOException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        lock (_sync)
        {
            _cancellation?.Dispose();
            _cancellation = null;
            _disposed = true;
        }
    }

    private sealed class AudioAccumulator(string processName, string direction, DateTimeOffset startedAt)
    {
        public string ProcessName { get; } = processName;
        public string Direction { get; } = direction;
        public DateTimeOffset StartedAt { get; set; } = startedAt;
        public DateTimeOffset EndedAt { get; set; } = startedAt;
        public DateTimeOffset LastPersistedAt { get; set; } = startedAt;
        public long ActiveTicks { get; set; }
    }
}
