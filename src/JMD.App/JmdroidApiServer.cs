using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QRCoder;
using JMD.Core;

namespace JMD.App;

internal sealed record JmdroidApiCommand(
    string Id,
    string Name,
    string Description,
    string Shortcut,
    bool Available,
    string? UnavailableReason,
    IReadOnlyList<string> SearchTerms,
    bool ShowWhenUnavailable = false,
    object? InputSchema = null,
    string? Icon = null,
    IReadOnlyList<string>? VoicePhrases = null);
internal sealed record JmdroidCommandInfo(
    string Id,
    string Name,
    string Description,
    string Shortcut,
    bool Available,
    string? UnavailableReason,
    object? InputSchema,
    string? Icon,
    IReadOnlyList<string> VoicePhrases);

internal sealed record JmdroidPairingInfo(string BaseUrl, string CertificateSha256, string QrPayload, byte[] QrPng, DateTimeOffset ExpiresAt);
internal sealed record JmdroidNetworkAddress(string InterfaceName, IPAddress Address)
{
    public string DisplayName => $"{InterfaceName} — {Address}";
}
internal sealed record JmdroidPairingRequestView(string Id, string DeviceName, string AppVersion, DateTimeOffset CreatedAt, string? IdentityPeerId = null);
internal sealed record DesktopConnectionRequestView(string Id, string ComputerName, string PeerId, string PublicKey, DateTimeOffset CreatedAt);
internal sealed record JmdroidExecutionResult(string Status, string? Text = null, string? Error = null, int? InputItemCount = null, int? OutputItemCount = null);

internal sealed class JmdroidApiServer : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan PairingLifetime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan IdleShutdownDelay = TimeSpan.FromHours(1);
    private const long MaxAttachmentUploadBytes = 25 * 1024 * 1024;
    private const int MaxAttachmentUploadFiles = 10;
    private const long MaxSingleAttachmentBytes = 20 * 1024 * 1024;
    private const int PreferredListeningPort = 47831;
    internal const int DiscoveryUdpPort = 47832;
    private readonly Func<IReadOnlyList<JmdroidApiCommand>> _getCommands;
    private readonly Func<string, JsonElement, CancellationToken, Task<JmdroidExecutionResult>> _executeCommand;
    private readonly IList<JmdroidPairedDevice> _devices;
    private readonly UserSettings _settings;
    private readonly Action _saveSettings;
    private readonly TodoTaskApiService _todoTaskApi;
    private readonly Func<string>? _getTaskAttachmentsFolder;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly object _idleStopLock = new();
    private readonly object _requestLock = new();
    private readonly object _connectionLock = new();
    private readonly ConcurrentDictionary<string, PendingPairing> _pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingDesktopConnection> _desktopConnections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _desktopApiNonces = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _discoveryLastResponses = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task<JmdroidExecutionResult>>> _executions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DeviceRateWindow> _deviceRates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _activeConnections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentBag<WebSocket>> _deviceSockets = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<WebSocket, SemaphoreSlim> _socketSendLocks = new();
    private readonly ConcurrentDictionary<string, ActiveScreenShare> _screenShares = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ActiveDesktopScreenShare> _desktopScreenShares = new(StringComparer.Ordinal);
    private CancellationTokenSource? _idleStopCancellation;
    private WebApplication? _application;
    private X509Certificate2? _certificate;
    private RSA? _certificatePrivateKey;
    private PairingSession? _pairingSession;
    private bool _pairingScreenOpen;
    private bool _disposed;
    private bool _keepAliveForNetworkDiscovery;
    private string? _baseUrl;
    private int _listeningPort;
    private int _httpDiagnosticPort;
    private bool _usesHttp;
    private int _preferredPort = PreferredListeningPort;
    private int _screenShareMaxFps = JmdroidScreenSharePolicy.DefaultMaxFramesPerSecond;
    private IPAddress? _listeningAddress;
    private UdpClient? _discoveryUdpClient;
    private CancellationTokenSource? _discoveryUdpCancellation;
    private Task? _discoveryUdpTask;

    public event Action? StateChanged;
    public event Action? PairingRequestsChanged;
    public event Action<string, string, string>? ScreenShareRequested;
    public event Action<string, ReadOnlyMemory<byte>>? ScreenShareFrameReceived;
    public event Action<string, string>? ScreenShareEnded;
    public event Action<string, string>? ScreenShareStatusChanged;
    public event Action<string, string, string, int, int, int>? DesktopScreenShareReady;
    public event Action<string, string>? DesktopScreenShareEnded;

    public int ScreenShareMaxFps
    {
        get => Volatile.Read(ref _screenShareMaxFps);
        set => Interlocked.Exchange(ref _screenShareMaxFps, JmdroidScreenSharePolicy.NormalizeFramesPerSecond(value));
    }

    public JmdroidApiServer(
        Func<IReadOnlyList<JmdroidApiCommand>> getCommands,
        Func<string, JsonElement, CancellationToken, Task<JmdroidExecutionResult>> executeCommand,
        IList<JmdroidPairedDevice> devices,
        UserSettings settings,
        Action saveSettings,
        TodoTaskApiService todoTaskApi,
        Func<string>? getTaskAttachmentsFolder = null)
    {
        _getCommands = getCommands;
        _executeCommand = executeCommand;
        _devices = devices;
        _settings = settings;
        _saveSettings = saveSettings;
        _todoTaskApi = todoTaskApi;
        _getTaskAttachmentsFolder = getTaskAttachmentsFolder;
    }

    public bool IsRunning => _application is not null;
    public int ConnectedDeviceCount { get { lock (_connectionLock) return _activeConnections.Count; } }
    public string? BaseUrl => _baseUrl;
    public IPAddress? ListeningAddress => _listeningAddress;
    public int ListeningPort => _listeningPort;
    public int HttpDiagnosticPort => _httpDiagnosticPort;
    public bool UsesHttp => _usesHttp;
    public string? DiscoveryError { get; private set; }
    public IReadOnlyList<JmdroidNetworkAddress> AvailableNetworkAddresses => GetLanAddresses();
    public IReadOnlyList<JmdroidPairedDevice> PairedDevices
    {
        get { lock (_requestLock) return _devices.ToArray(); }
    }
    public IReadOnlyList<DesktopConnectionRequestView> GetPendingDesktopConnections()
        => _desktopConnections.Values.Where(request => request.State == "pending" && DateTimeOffset.UtcNow - request.CreatedAt <= TimeSpan.FromMinutes(5))
            .OrderBy(request => request.CreatedAt)
            .Select(request => new DesktopConnectionRequestView(request.Id, request.ComputerName, request.PeerId, request.PublicKey, request.CreatedAt)).ToArray();

    public IReadOnlyList<DesktopPairedPeer> DesktopPeers => _settings.DesktopPeers.ToArray();

    public bool ApproveDesktopConnection(string requestId)
    {
        if (!_desktopConnections.TryGetValue(requestId, out var request) || request.State != "pending") return false;
        lock (_requestLock)
        {
            if (request.State != "pending") return false;
            var url = request.Scheme + "://" + request.RemoteAddress + ":" + request.RemotePort;
            var existing = _settings.DesktopPeers.FirstOrDefault(peer => peer.Id == request.PeerId);
            if (existing is null)
                _settings.DesktopPeers.Add(new DesktopPairedPeer { Id = request.PeerId, Name = request.ComputerName, PublicKey = request.PublicKey, BaseUrl = url });
            else { existing.Name = request.ComputerName; existing.PublicKey = request.PublicKey; existing.BaseUrl = url; }
            request.State = "approved";
            request.ApprovalSignature = DesktopPeerIdentity.Sign(_settings, $"approved\n{request.Id}\n{request.PeerId}\n{DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey)}");
            _saveSettings();
        }
        StateChanged?.Invoke();
        return true;
    }

    public bool DenyDesktopConnection(string requestId)
    {
        if (!_desktopConnections.TryGetValue(requestId, out var request) || request.State != "pending") return false;
        request.State = "denied";
        StateChanged?.Invoke();
        return true;
    }

    public void UpdateDesktopPeerAddress(string peerId, Uri baseUri)
    {
        var peer = _settings.DesktopPeers.FirstOrDefault(candidate => candidate.Id == peerId);
        if (peer is null || peer.BaseUrl == baseUri.ToString().TrimEnd('/')) return;
        peer.BaseUrl = baseUri.ToString().TrimEnd('/');
        _saveSettings();
    }
    public bool IsDeviceConnected(string deviceId) { lock (_connectionLock) return _activeConnections.ContainsKey(deviceId); }

    public async Task<JmdroidExecutionResult> StartScreenShareAsync(JmdroidPairedDevice device, CancellationToken cancellationToken = default)
    {
        if (_screenShares.TryGetValue(device.Id, out var existing))
        {
            ScreenShareRequested?.Invoke(device.Id, device.Name, existing.ShareId);
            return new JmdroidExecutionResult("succeeded", "A transmissão da tela já está em andamento.");
        }
        if (!_deviceSockets.TryGetValue(device.Id, out var sockets))
            return new JmdroidExecutionResult("failed", Error: "O celular não está conectado ao JMD. Abra o app e aguarde a conexão.");

        var socket = sockets.FirstOrDefault(candidate => candidate.State == WebSocketState.Open);
        if (socket is null)
            return new JmdroidExecutionResult("failed", Error: "O celular não está conectado ao JMD. Abra o app e aguarde a conexão.");

        var maxFps = ScreenShareMaxFps;
        var share = new ActiveScreenShare(Guid.NewGuid().ToString("N"), device.Name, socket, maxFps);
        if (!_screenShares.TryAdd(device.Id, share))
            return await StartScreenShareAsync(device, cancellationToken);

        try
        {
            await SendSessionMessageAsync(socket, new
            {
                type = "screen_share.start",
                shareId = share.ShareId,
                maxFps,
                maxDimension = JmdroidScreenSharePolicy.MaxDimension,
                maxFrameBytes = JmdroidScreenSharePolicy.MaxFrameBytes,
                format = "jpeg",
                quality = 65
            }, cancellationToken);
            ScreenShareRequested?.Invoke(device.Id, device.Name, share.ShareId);
            return new JmdroidExecutionResult("succeeded", "Solicitação enviada. Autorize a captura de tela no Android para iniciar a transmissão.");
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            _screenShares.TryRemove(device.Id, out _);
            ScreenShareEnded?.Invoke(device.Id, "Não foi possível solicitar a captura de tela ao celular.");
            return new JmdroidExecutionResult("failed", Error: "Não foi possível solicitar a captura de tela ao celular.");
        }
    }

    public async Task StopScreenShareAsync(string deviceId)
    {
        if (!_screenShares.TryRemove(deviceId, out var share)) return;
        try
        {
            if (share.Socket.State == WebSocketState.Open)
                await SendSessionMessageAsync(share.Socket, new { type = "screen_share.stop", shareId = share.ShareId }, CancellationToken.None);
        }
        catch (Exception exception) when (exception is WebSocketException or ObjectDisposedException or OperationCanceledException) { }
        ScreenShareEnded?.Invoke(deviceId, "Compartilhamento encerrado.");
    }

    public async Task<bool> SendScreenShareInputAsync(string deviceId, string shareId, string action, double x, double y, int deltaX, int deltaY,
        int frameWidth, int frameHeight, double? endX = null, double? endY = null, int durationMilliseconds = 0)
    {
        if (!JmdroidScreenShareInputPolicy.IsValid(action, x, y, deltaX, deltaY, endX, endY, durationMilliseconds) ||
            frameWidth <= 0 || frameHeight <= 0) return false;
        if (!_screenShares.TryGetValue(deviceId, out var share) || share.ShareId != shareId || !share.TryAcceptInput(DateTimeOffset.UtcNow)) return false;
        try
        {
            await SendSessionMessageAsync(share.Socket, new
            {
                type = "screen_share.input",
                shareId,
                action,
                x,
                y,
                frameWidth,
                frameHeight,
                deltaX,
                deltaY,
                endX,
                endY,
                durationMilliseconds
            }, CancellationToken.None);
            return true;
        }
        catch (Exception exception) when (exception is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            return false;
        }
    }

    public async Task<bool> SendScreenShareTextAsync(string deviceId, string shareId, string text)
    {
        if (!JmdroidScreenShareInputPolicy.IsValidText(text) ||
            !_screenShares.TryGetValue(deviceId, out var share) || share.ShareId != shareId ||
            !share.TryAcceptInput(DateTimeOffset.UtcNow)) return false;
        try
        {
            await SendSessionMessageAsync(share.Socket, new { type = "screen_share.text", shareId, text }, CancellationToken.None);
            return true;
        }
        catch (Exception exception) when (exception is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            return false;
        }
    }

    public bool IsDesktopScreenShareActive(string deviceId) => _desktopScreenShares.ContainsKey(deviceId);

    public async Task<JmdroidExecutionResult> StartDesktopScreenShareAsync(JmdroidPairedDevice device, CancellationToken cancellationToken = default)
    {
        if (!_deviceSockets.TryGetValue(device.Id, out var sockets))
            return new JmdroidExecutionResult("failed", Error: "O celular não está conectado ao JMD. Abra o app e tente novamente.");
        var socket = sockets.FirstOrDefault(candidate => candidate.State == WebSocketState.Open);
        if (socket is null)
            return new JmdroidExecutionResult("failed", Error: "O celular não está conectado ao JMD. Abra o app e tente novamente.");

        if (_desktopScreenShares.TryGetValue(device.Id, out var existing))
        {
            if (existing.Socket == socket)
            {
                try
                {
                    await SendDesktopScreenShareStartAsync(existing, cancellationToken);
                    return new JmdroidExecutionResult("succeeded", "O pedido para mostrar a tela do computador foi reenviado ao celular.");
                }
                catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException)
                {
                    _desktopScreenShares.TryRemove(device.Id, out _);
                    DesktopScreenShareEnded?.Invoke(device.Id, "A conexão com o Android foi encerrada.");
                    return new JmdroidExecutionResult("failed", Error: "A conexão com o Android foi encerrada.");
                }
            }
            await StopDesktopScreenShareAsync(device.Id);
        }

        var share = new ActiveDesktopScreenShare(Guid.NewGuid().ToString("N"), device.Name, socket, ScreenShareMaxFps);
        if (!_desktopScreenShares.TryAdd(device.Id, share))
            return await StartDesktopScreenShareAsync(device, cancellationToken);

        try
        {
            await SendDesktopScreenShareStartAsync(share, cancellationToken);
            return new JmdroidExecutionResult("succeeded", "Pedido enviado. O celular abrirá a visualização e informará a resolução para otimizar a transmissão.");
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            _desktopScreenShares.TryRemove(device.Id, out _);
            DesktopScreenShareEnded?.Invoke(device.Id, "Não foi possível solicitar a visualização da tela do computador.");
            return new JmdroidExecutionResult("failed", Error: "Não foi possível solicitar a visualização da tela do computador.");
        }
    }

    private Task SendDesktopScreenShareStartAsync(ActiveDesktopScreenShare share, CancellationToken cancellationToken)
        => SendSessionMessageAsync(share.Socket, new
        {
            type = "desktop_screen_share.start",
            shareId = share.ShareId,
            maxFps = share.MaxFps,
            maxDimension = JmdroidScreenSharePolicy.DesktopToAndroidMaxDimension,
            maxFrameBytes = JmdroidScreenSharePolicy.DesktopToAndroidMaxFrameBytes,
            format = "jpeg",
            quality = JmdroidScreenSharePolicy.DesktopToAndroidJpegQuality
        }, cancellationToken);

    public async Task StopDesktopScreenShareAsync(string deviceId)
    {
        if (!_desktopScreenShares.TryRemove(deviceId, out var share)) return;
        try
        {
            if (share.Socket.State == WebSocketState.Open)
                await SendSessionMessageAsync(share.Socket, new { type = "desktop_screen_share.stop", shareId = share.ShareId }, CancellationToken.None);
        }
        catch (Exception exception) when (exception is WebSocketException or ObjectDisposedException or OperationCanceledException) { }
        DesktopScreenShareEnded?.Invoke(deviceId, "Compartilhamento encerrado.");
    }

    public async Task SendDesktopScreenShareFrameAsync(string deviceId, string shareId, byte[] jpeg, CancellationToken cancellationToken)
    {
        if (jpeg.Length > JmdroidScreenSharePolicy.DesktopToAndroidMaxFrameBytes || !JmdroidScreenSharePolicy.IsValidJpegFrame(jpeg))
            throw new InvalidDataException("O quadro JPEG excede o limite de tamanho ou não é válido.");
        if (!_desktopScreenShares.TryGetValue(deviceId, out var share) || share.ShareId != shareId || !share.IsReady) return;
        if (share.Socket.State != WebSocketState.Open)
            throw new WebSocketException("A sessão do celular foi desconectada.");

        var sendLock = _socketSendLocks.GetValue(share.Socket, _ => new SemaphoreSlim(1, 1));
        await sendLock.WaitAsync(cancellationToken);
        try
        {
            if (share.Socket.State != WebSocketState.Open)
                throw new WebSocketException("A sessão do celular foi desconectada.");
            await share.Socket.SendAsync(new ArraySegment<byte>(jpeg), WebSocketMessageType.Binary, true, cancellationToken);
        }
        finally { sendLock.Release(); }
    }

    public JmdroidScreenShareViewport GetDesktopScreenShareViewport(string deviceId, string shareId)
        => _desktopScreenShares.TryGetValue(deviceId, out var share) && share.ShareId == shareId
            ? share.GetViewport()
            : JmdroidScreenShareViewport.FullScreen;

    public async Task FailDesktopScreenShareAsync(string deviceId, string shareId, string message)
    {
        if (!_desktopScreenShares.TryGetValue(deviceId, out var share) || share.ShareId != shareId) return;
        try
        {
            if (share.Socket.State == WebSocketState.Open)
                await SendSessionMessageAsync(share.Socket, new { type = "desktop_screen_share.error", shareId, message }, CancellationToken.None);
        }
        catch (Exception exception) when (exception is WebSocketException or ObjectDisposedException or OperationCanceledException) { }
        _desktopScreenShares.TryRemove(deviceId, out _);
        DesktopScreenShareEnded?.Invoke(deviceId, message);
    }

    public async Task<JmdroidPairingInfo> OpenPairingScreenAsync(
        IPAddress? preferredAddress = null,
        bool useHttp = false,
        CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            CancelIdleShutdown();
            if (preferredAddress is not null && !GetLanAddresses().Any(candidate => candidate.Address.Equals(preferredAddress)))
                throw new InvalidOperationException("O endereço selecionado não pertence a uma interface IPv4 privada ativa.");

            var requestedAddress = preferredAddress ?? GetLanAddress();
            if (_application is not null &&
                (!_listeningAddress!.Equals(requestedAddress) || _usesHttp != useHttp))
            {
                if (_activeConnections.Count > 0)
                    throw new InvalidOperationException("Desconecte os aparelhos antes de trocar a interface de rede.");
                _pairingScreenOpen = false;
                _pairingSession = null;
                CancelIdleShutdown();
                await StopIfIdleAsync(force: true);
            }

            if (_application is null)
                await StartListenerAsync(requestedAddress, useHttp, cancellationToken);

            _pairingScreenOpen = true;
            foreach (var pending in _pending.Values) pending.State = "expired";
            var ipAddress = _listeningAddress ?? GetLanAddress();
            var fingerprint = _certificate is null
                ? string.Empty
                : Convert.ToHexString(SHA256.HashData(_certificate.RawData));
            var scheme = _usesHttp ? "http" : "https";
            var baseUrl = _baseUrl ?? $"{scheme}://{ipAddress}:{_listeningPort}";
            _baseUrl = baseUrl;
            var session = new PairingSession(
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
                CreateSecret(),
                DateTimeOffset.UtcNow.Add(PairingLifetime));
            _pairingSession = session;
            var payload = JsonSerializer.Serialize(new PairingQrPayload(
                "jmd-pairing", 1, baseUrl, fingerprint, session.Id, session.Secret, session.ExpiresAt), JsonOptions);
            using var qrData = QRCodeGenerator.GenerateQrCode(payload, QRCodeGenerator.ECCLevel.Q);
            var qrPng = new PngByteQRCode(qrData).GetGraphic(8);
            StateChanged?.Invoke();
            return new JmdroidPairingInfo(baseUrl, fingerprint, payload, qrPng, session.ExpiresAt);
        }
        finally { _lifecycleLock.Release(); }
    }

    public async Task StartForNetworkDiscoveryAsync(bool useHttp, CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            CancelIdleShutdown();
            var address = _listeningAddress is { } listeningAddress && GetLanAddresses().Any(candidate => candidate.Address.Equals(listeningAddress))
                ? listeningAddress
                : GetLanAddress();
            if (_application is not null && (_usesHttp != useHttp || !_listeningAddress!.Equals(address)))
            {
                _pairingScreenOpen = false;
                _pairingSession = null;
                await StopIfIdleAsync(force: true);
            }
            if (_application is null)
                await StartListenerAsync(address, useHttp, cancellationToken);
            _pairingScreenOpen = false;
            _pairingSession = null;
            _keepAliveForNetworkDiscovery = true;
        }
        finally { _lifecycleLock.Release(); }
    }

    public IReadOnlyList<JmdroidPairingRequestView> GetPendingRequests()
    {
        foreach (var request in _pending.Values.Where(item => item.IdentityPeerId is not null && item.State == "pending" &&
                                                              DateTimeOffset.UtcNow - item.CreatedAt > TimeSpan.FromMinutes(5)))
            request.State = "expired";
        return _pending.Values
            .Where(item => item.State == "pending")
            .OrderBy(item => item.CreatedAt)
            .Select(item => new JmdroidPairingRequestView(item.Id, item.DeviceName, item.AppVersion, item.CreatedAt, item.IdentityPeerId))
            .ToArray();
    }

    public bool ApprovePairing(string requestId)
    {
        if (!_pending.TryGetValue(requestId, out var request) || request.State != "pending") return false;
        lock (_requestLock)
        {
            if (request.State != "pending") return false;
            if (request.IdentityPeerId is not null)
            {
                if (DateTimeOffset.UtcNow - request.CreatedAt > TimeSpan.FromMinutes(5))
                {
                    request.State = "expired";
                    return false;
                }
                if (_devices.Any(device => device.Id == request.IdentityPeerId && device.PublicKey != request.IdentityPublicKey))
                    return false;
                IssueIdentityPairingApproval(request);
            }
            else
            {
                if (_pairingSession is not { } session || request.SessionId != session.Id || session.ExpiresAt <= DateTimeOffset.UtcNow)
                    return false;
                var token = CreateSecret();
                request.DeviceId = Guid.NewGuid().ToString("N");
                request.AccessToken = token;
                request.State = "approved";
                _devices.Add(new JmdroidPairedDevice
                {
                    Id = request.DeviceId,
                    Name = request.DeviceName,
                    TokenSha256 = TokenHash(token),
                    PairedAt = DateTimeOffset.UtcNow
                });
                _saveSettings();
            }
        }
        PairingRequestsChanged?.Invoke();
        return true;
    }

    private void IssueIdentityPairingApproval(PendingPairing request)
    {
        var peerId = request.IdentityPeerId!;
        var publicKey = request.IdentityPublicKey!;
        var token = CreateSecret();
        var device = _devices.FirstOrDefault(candidate => candidate.Id == peerId);
        if (device is null)
        {
            device = new JmdroidPairedDevice { Id = peerId, PairedAt = DateTimeOffset.UtcNow };
            _devices.Add(device);
        }
        device.Name = request.DeviceName;
        device.PublicKey = publicKey;
        device.TokenSha256 = TokenHash(token);
        request.DeviceId = device.Id;
        request.AccessToken = token;
        request.State = "approved";
        _saveSettings();
    }

    private static string MobilePairingStatePayload(string requestId, string state, string devicePeerId,
        string serverPeerId, string? accessToken)
        => $"mobile-pairing-state\n{requestId}\n{state}\n{devicePeerId}\n{serverPeerId}\n{(accessToken is null ? string.Empty : TokenHash(accessToken))}";

    public bool DenyPairing(string requestId)
    {
        if (!_pending.TryGetValue(requestId, out var request) || request.State != "pending") return false;
        request.State = "denied";
        PairingRequestsChanged?.Invoke();
        return true;
    }

    public async Task RevokeDeviceAsync(string deviceId)
    {
        lock (_requestLock)
        {
            var device = _devices.FirstOrDefault(item => item.Id == deviceId);
            if (device is null) return;
            _devices.Remove(device);
            _saveSettings();
        }
        await StopScreenShareAsync(deviceId);
        await StopDesktopScreenShareAsync(deviceId);
        if (_deviceSockets.TryRemove(deviceId, out var sockets))
        {
            foreach (var socket in sockets)
            {
                try { await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Device revoked", CancellationToken.None); }
                catch (WebSocketException) { }
            }
        }
        StateChanged?.Invoke();
        ScheduleStopWhenIdle();
    }

    public async Task ClosePairingScreenAsync()
    {
        await _lifecycleLock.WaitAsync();
        try
        {
            _pairingScreenOpen = false;
            _pairingSession = null;
            foreach (var request in _pending.Values.Where(item => item.State == "pending")) request.State = "expired";
            _pending.Clear();
            ScheduleStopWhenIdle();
        }
        finally { _lifecycleLock.Release(); }
    }

    private async Task StartListenerAsync(IPAddress listeningAddress, bool useHttp, CancellationToken cancellationToken)
    {
        var port = _preferredPort;
        async Task<(WebApplication App, X509Certificate2? Certificate, RSA? PrivateKey)> StartOnPortAsync(int candidatePort)
        {
            X509Certificate2? certificate = null;
            RSA? privateKey = null;
            if (!useHttp) (certificate, privateKey) = CreateServerCertificate(listeningAddress);
            WebApplication? app = null;
            try
            {
                var builder = WebApplication.CreateSlimBuilder();
                builder.Logging.ClearProviders();
                builder.Logging.SetMinimumLevel(LogLevel.Debug);
                builder.Logging.AddProvider(new JmdroidLoggerProvider());
                builder.WebHost.ConfigureKestrel(options =>
                {
                    options.Limits.MaxRequestBodySize = 1_048_576;
                    // Bind only the interface selected for this pairing session. Binding every
                    // detected adapter makes startup depend on VPN, virtual, and policy-managed
                    // interfaces that the phone may not be able to reach.
                    foreach (var address in new[] { listeningAddress, IPAddress.Loopback }.Distinct())
                        options.Listen(address, candidatePort, listen =>
                        {
                            if (certificate is not null) listen.UseHttps(certificate);
                        });
                    // Diagnostic only: expose the same status page over plain HTTP on loopback.
                    // Port 0 lets Kestrel choose a free port, and this endpoint is never reachable
                    // from the LAN or included in the Android pairing QR.
                    options.Listen(IPAddress.Loopback, 0);
                });
                app = builder.Build();
                app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
                app.Use(async (context, next) =>
                {
                    if (!context.Request.Path.StartsWithSegments("/api/v1/tasks") ||
                        string.IsNullOrWhiteSpace(context.Request.Headers["X-JMD-Peer-Id"].ToString()))
                    {
                        await next();
                        return;
                    }

                    var originalBody = context.Response.Body;
                    await using var responseBuffer = new MemoryStream();
                    context.Response.Body = responseBuffer;
                    try { await next(); }
                    finally
                    {
                        context.Response.Body = originalBody;
                        var responseBytes = responseBuffer.ToArray();
                        if (context.Items.ContainsKey("JmdDesktopPeerAuthenticated"))
                        {
                            var nonce = context.Request.Headers["X-JMD-Nonce"].ToString();
                            var peerId = DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey);
                            var path = context.Request.Path + context.Request.QueryString;
                            var digest = Convert.ToHexString(SHA256.HashData(responseBytes));
                            var signed = $"response\n{context.Request.Method}\n{path}\n{context.Response.StatusCode}\n{nonce}\n{digest}";
                            context.Response.Headers["X-JMD-Peer-Id"] = peerId;
                            context.Response.Headers["X-JMD-Response-Signature"] = DesktopPeerIdentity.Sign(_settings, signed);
                        }
                        context.Response.ContentLength = responseBytes.Length;
                        await originalBody.WriteAsync(responseBytes, context.RequestAborted);
                    }
                });
                app.Use(async (context, next) =>
                {
                    CancelIdleShutdown();
                    try { await next(); }
                    finally { ScheduleStopWhenIdle(); }
                });
                MapRoutes(app);
                await app.StartAsync(cancellationToken);
                return (app, certificate, privateKey);
            }
            catch
            {
                if (app is not null) await app.DisposeAsync();
                certificate?.Dispose();
                privateKey?.Dispose();
                throw;
            }
        }

        (WebApplication App, X509Certificate2? Certificate, RSA? PrivateKey) started;
        try
        {
            started = await StartOnPortAsync(port);
        }
        catch (Exception exception) when (IsPortUnavailable(exception))
        {
            port = ReserveEphemeralPort(listeningAddress);
            started = await StartOnPortAsync(port);
        }

        _preferredPort = port;
        _application = started.App;
        _certificate = started.Certificate;
        _certificatePrivateKey = started.PrivateKey;
        _listeningPort = port;
        _listeningAddress = listeningAddress;
        _usesHttp = useHttp;
        var serverAddresses = started.App.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        _httpDiagnosticPort = serverAddresses?.Addresses
            .Select(address => Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri : null)
            .Where(uri => uri is not null && uri.Scheme == Uri.UriSchemeHttp &&
                          IPAddress.TryParse(uri.Host, out var parsedAddress) && IPAddress.IsLoopback(parsedAddress))
            .Select(uri => uri!.Port)
            .FirstOrDefault() ?? 0;
        _baseUrl = $"{(useHttp ? "http" : "https")}://{listeningAddress}:{port}";
        StartUdpDiscoveryResponder();
        StateChanged?.Invoke();
    }

    private void StartUdpDiscoveryResponder()
    {
        if (_discoveryUdpClient is not null) return;
        try
        {
            var client = new UdpClient(new IPEndPoint(IPAddress.Any, DiscoveryUdpPort));
            var cancellation = new CancellationTokenSource();
            _discoveryUdpClient = client;
            _discoveryUdpCancellation = cancellation;
            _discoveryUdpTask = Task.Run(() => ListenForDiscoveryBroadcastsAsync(client, cancellation.Token));
            DiscoveryError = null;
        }
        catch (SocketException exception)
        {
            DiscoveryError = $"A descoberta por broadcast não pôde abrir a porta UDP {DiscoveryUdpPort}: {exception.Message}";
            CriticalErrorLog.Write("Iniciar descoberta UDP do JMDroid", exception);
        }
    }

    private async Task ListenForDiscoveryBroadcastsAsync(UdpClient client, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var received = await client.ReceiveAsync(cancellationToken);
                if (received.Buffer.Length is 0 or > 512 || !IsPrivateAddress(received.RemoteEndPoint.Address)) continue;
                using var document = JsonDocument.Parse(received.Buffer);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("service", out var service) || service.ValueKind != JsonValueKind.String || service.GetString() != "jmdroid-discovery" ||
                    !root.TryGetProperty("apiVersion", out var apiVersion) || apiVersion.ValueKind != JsonValueKind.Number || !apiVersion.TryGetInt32(out var version) || version != 1 ||
                    !root.TryGetProperty("nonce", out var nonceElement) || nonceElement.ValueKind != JsonValueKind.String) continue;
                var nonce = nonceElement.GetString();
                if (nonce is null || nonce.Length is < 32 or > 64 || nonce.Any(character => !Uri.IsHexDigit(character))) continue;

                var remoteKey = received.RemoteEndPoint.Address.ToString();
                var now = DateTimeOffset.UtcNow;
                if (_discoveryLastResponses.TryGetValue(remoteKey, out var lastResponse) && now - lastResponse < TimeSpan.FromMilliseconds(350)) continue;
                _discoveryLastResponses[remoteKey] = now;
                if (_discoveryLastResponses.Count > 1024)
                    foreach (var stale in _discoveryLastResponses.Where(item => now - item.Value > TimeSpan.FromMinutes(2)).Take(512))
                        _discoveryLastResponses.TryRemove(stale.Key, out _);

                var serverPeerId = DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey);
                var certificateSha256 = _certificate is null ? string.Empty : Convert.ToHexString(SHA256.HashData(_certificate.RawData));
                var computerName = Environment.MachineName;
                var scheme = _usesHttp ? "http" : "https";
                var port = _listeningPort;
                var signature = DesktopPeerIdentity.Sign(_settings,
                    $"discovery\n{nonce}\n{serverPeerId}\n{computerName}\n{port.ToString(CultureInfo.InvariantCulture)}\n{scheme}\n{certificateSha256}");
                var response = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    service = "jmd",
                    apiVersion = 1,
                    nonce,
                    computerName,
                    port,
                    scheme,
                    appVersion = typeof(JmdroidApiServer).Assembly.GetName().Version?.ToString(),
                    peerId = serverPeerId,
                    publicKey = _settings.DesktopIdentityPublicKey,
                    certificateSha256,
                    signature
                }, JsonOptions);
                await client.SendAsync(response, received.RemoteEndPoint, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (ObjectDisposedException) { break; }
            catch (JsonException) { }
            catch (SocketException exception) when (cancellationToken.IsCancellationRequested || exception.SocketErrorCode == SocketError.Interrupted) { break; }
            catch (Exception exception) when (exception is SocketException or IOException)
            {
                CriticalErrorLog.Write("Responder de descoberta UDP do JMDroid", exception);
            }
            catch (Exception exception)
            {
                CriticalErrorLog.Write("Responder de descoberta UDP do JMDroid", exception);
                break;
            }
        }
    }

    private async Task StopUdpDiscoveryResponderAsync()
    {
        var client = _discoveryUdpClient;
        var cancellation = _discoveryUdpCancellation;
        var task = _discoveryUdpTask;
        _discoveryUdpClient = null;
        _discoveryUdpCancellation = null;
        _discoveryUdpTask = null;
        cancellation?.Cancel();
        client?.Dispose();
        if (task is not null)
        {
            try { await task; }
            catch (OperationCanceledException) { }
            catch (Exception exception) { CriticalErrorLog.Write("Parar descoberta UDP do JMDroid", exception); }
        }
        cancellation?.Dispose();
    }

    private void MapRoutes(WebApplication app)
    {
        app.MapGet("/", async context =>
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store";
            await context.Response.WriteAsync("""
                <!doctype html>
                <html lang="pt-BR">
                <head>
                  <meta charset="utf-8">
                  <meta name="viewport" content="width=device-width, initial-scale=1">
                  <title>JMD · Serviço de pareamento</title>
                  <style>
                    :root { color-scheme: dark; font: 16px/1.5 system-ui, sans-serif; background: #17191f; color: #f4f5f7; }
                    body { box-sizing: border-box; min-height: 100vh; margin: 0; display: grid; place-items: center; padding: 24px; }
                    main { width: min(100%, 520px); box-sizing: border-box; padding: 32px; border: 1px solid #393d47; border-radius: 16px; background: #22252d; }
                    h1 { margin: 0 0 8px; font-size: 28px; }
                    p { color: #bec3cc; }
                    .status { display: inline-flex; align-items: center; gap: 9px; margin-top: 12px; padding: 9px 13px; border-radius: 999px; background: #303d2b; color: #b4f36a; font-weight: 650; }
                    .dot { width: 9px; height: 9px; border-radius: 50%; background: currentColor; }
                    a { color: #b4f36a; }
                  </style>
                </head>
                <body>
                  <main>
                    <h1>JMD · Pareamento com celular</h1>
                    <p>Esta página confirma que o serviço local do JMD está respondendo neste endereço.</p>
                    <div class="status"><span class="dot"></span>Serviço ativo</div>
                    <p>Para conectar um celular, procure este JMD na rede pelo JMDroid ou use o QR code como alternativa. Aprove o primeiro pedido no computador.</p>
                    <p>Verificação técnica: <a href="/health">/health</a></p>
                  </main>
                </body>
                </html>
                """, context.RequestAborted);
        });

        app.MapGet("/health", () => Results.Json(new
        {
            status = "ok",
            service = "jmdroid-pairing",
            timestamp = DateTimeOffset.UtcNow
        }));

        app.MapGet("/api/v1/discovery", () => Results.Json(new
        {
            service = "jmd",
            computerName = Environment.MachineName,
            apiVersion = 1,
            port = _listeningPort,
            scheme = _usesHttp ? "http" : "https",
            appVersion = typeof(JmdroidApiServer).Assembly.GetName().Version?.ToString(),
            peerId = DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey),
            publicKey = _settings.DesktopIdentityPublicKey
        }));

        app.MapGet("/api/v1/desktop/identity/{nonce}", async context =>
        {
            var nonce = Convert.ToString(context.Request.RouteValues["nonce"]);
            var remote = context.Connection.RemoteIpAddress;
            if (remote is null || !IsPrivateAddress(remote) || nonce is null || nonce.Length != 64 || nonce.Any(character => !Uri.IsHexDigit(character)))
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_identity_challenge", "Desafio de identidade inválido.");
                return;
            }
            var peerId = DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey);
            await context.Response.WriteAsJsonAsync(new
            {
                peerId,
                publicKey = _settings.DesktopIdentityPublicKey,
                signature = DesktopPeerIdentity.Sign(_settings, $"identity\n{nonce}\n{peerId}")
            }, JsonOptions, context.RequestAborted);
        });

        app.MapGet("/api/v1/identity/{nonce}", async context =>
        {
            var nonce = Convert.ToString(context.Request.RouteValues["nonce"]);
            var remote = context.Connection.RemoteIpAddress;
            if (remote is null || !IsPrivateAddress(remote) || nonce is null || nonce.Length != 64 || nonce.Any(character => !Uri.IsHexDigit(character)))
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_identity_challenge", "Desafio de identidade inválido.");
                return;
            }
            var peerId = DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey);
            await context.Response.WriteAsJsonAsync(new
            {
                peerId,
                publicKey = _settings.DesktopIdentityPublicKey,
                signature = DesktopPeerIdentity.Sign(_settings, $"identity\n{nonce}\n{peerId}")
            }, JsonOptions, context.RequestAborted);
        });

        app.MapPost("/api/v1/desktop/connections", async context =>
        {
            var body = await context.Request.ReadFromJsonAsync<DesktopConnectionClaim>(JsonOptions, context.RequestAborted);
            if (body is null || string.IsNullOrWhiteSpace(body.RequestId) || body.RequestId.Length is > 64 or < 24 ||
                string.IsNullOrWhiteSpace(body.ComputerName) || body.ComputerName.Length > 80 ||
                string.IsNullOrWhiteSpace(body.PublicKey) || body.PublicKey.Length > 4096 ||
                body.Port is < 1 or > 65535 || body.Scheme is not ("http" or "https") ||
                body.PeerId != DesktopPeerIdentity.PeerId(body.PublicKey) ||
                Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - body.Timestamp) > 120 ||
                !DesktopPeerIdentity.Verify(body.PublicKey,
                    $"connect\n{body.RequestId}\n{body.ComputerName}\n{body.PeerId}\n{body.Port}\n{body.Scheme}\n{body.Timestamp}", body.Signature))
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_connection_request", "Pedido de conexão inválido.");
                return;
            }
            if (body.PeerId == DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey))
            {
                await WriteErrorAsync(context, StatusCodes.Status409Conflict, "same_computer", "Este JMD já é este computador.");
                return;
            }
            var remote = context.Connection.RemoteIpAddress;
            if (remote is null || !IsPrivateAddress(remote))
            {
                await WriteErrorAsync(context, StatusCodes.Status403Forbidden, "private_network_only", "Conexões JMD só são aceitas pela rede privada local.");
                return;
            }
            var pending = new PendingDesktopConnection(body.RequestId, body.ComputerName.Trim(), body.PeerId, body.PublicKey,
                remote.ToString(), body.Port, body.Scheme, DateTimeOffset.UtcNow);
            if (!_desktopConnections.TryAdd(body.RequestId, pending))
            {
                await WriteErrorAsync(context, StatusCodes.Status409Conflict, "duplicate_request", "Este pedido de conexão já foi recebido.");
                return;
            }
            PairingRequestsChanged?.Invoke();
            context.Response.StatusCode = StatusCodes.Status202Accepted;
            await context.Response.WriteAsJsonAsync(new { state = pending.State, requestId = pending.Id }, JsonOptions, context.RequestAborted);
        });

        app.MapGet("/api/v1/desktop/connections/{requestId}", async context =>
        {
            var requestId = Convert.ToString(context.Request.RouteValues["requestId"]);
            if (requestId is null || !_desktopConnections.TryGetValue(requestId, out var request))
            {
                await WriteErrorAsync(context, StatusCodes.Status404NotFound, "request_not_found", "Pedido de conexão inexistente.");
                return;
            }
            if (request.State == "pending" && DateTimeOffset.UtcNow - request.CreatedAt > TimeSpan.FromMinutes(5))
                request.State = "expired";
            var response = new
            {
                state = request.State,
                requestId = request.Id,
                peerId = DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey),
                computerName = Environment.MachineName,
                publicKey = _settings.DesktopIdentityPublicKey,
                signature = request.ApprovalSignature
            };
            await context.Response.WriteAsJsonAsync(response, JsonOptions, context.RequestAborted);
        });

        app.MapPost("/api/v1/pairing/requests", async context =>
        {
            var payload = await context.Request.ReadFromJsonAsync<PairingClaim>(JsonOptions, context.RequestAborted);
            var session = _pairingSession;
            if (payload is null || session is null || !_pairingScreenOpen || session.ExpiresAt <= DateTimeOffset.UtcNow ||
                payload.SessionId != session.Id || !FixedTimeTextEquals(payload.PairingSecret, session.Secret))
            {
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "invalid_pairing_session", "Sessão de pareamento inválida ou expirada.");
                return;
            }

            if (string.IsNullOrWhiteSpace(payload.DeviceName) || payload.DeviceName.Length > 80 || string.IsNullOrWhiteSpace(payload.AppVersion) || payload.AppVersion.Length > 32)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Identificação do aparelho inválida.");
                return;
            }

            PendingPairing? request = null;
            lock (_requestLock)
            {
                if (!session.Claimed && ReferenceEquals(_pairingSession, session) && _pairingScreenOpen &&
                    !_pending.Values.Any(item => item.State == "pending" && item.SessionId == session.Id))
                {
                    request = new PendingPairing(Guid.NewGuid().ToString("N"), session.Id, payload.DeviceName.Trim(), payload.AppVersion.Trim());
                    session.Claimed = true;
                    _pending[request.Id] = request;
                }
            }
            if (request is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status429TooManyRequests, "rate_limited", "Já existe um pedido aguardando aprovação.");
                return;
            }
            PairingRequestsChanged?.Invoke();
            context.Response.StatusCode = StatusCodes.Status202Accepted;
            await context.Response.WriteAsJsonAsync(new
            {
                requestId = request.Id,
                state = "pending",
                pollAfterMs = 1500,
                computerName = Environment.MachineName
            }, JsonOptions, context.RequestAborted);
        });

        app.MapPost("/api/v1/pairing/identity-requests", async context =>
        {
            var body = await context.Request.ReadFromJsonAsync<IdentityPairingClaim>(JsonOptions, context.RequestAborted);
            var remote = context.Connection.RemoteIpAddress;
            if (remote is null || !IsPrivateAddress(remote))
            {
                await WriteErrorAsync(context, StatusCodes.Status403Forbidden, "private_network_only", "O pareamento só é aceito pela rede privada local.");
                return;
            }
            if (body is null || string.IsNullOrWhiteSpace(body.RequestId) || body.RequestId.Length is < 48 or > 64 || body.RequestId.Any(character => !Uri.IsHexDigit(character)) ||
                string.IsNullOrWhiteSpace(body.DeviceName) || body.DeviceName.Length > 80 ||
                string.IsNullOrWhiteSpace(body.AppVersion) || body.AppVersion.Length > 32 ||
                string.IsNullOrWhiteSpace(body.PublicKey) || body.PublicKey.Length > 4096 ||
                body.PeerId != DesktopPeerIdentity.PeerId(body.PublicKey) ||
                Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - body.Timestamp) > 120 ||
                !DesktopPeerIdentity.Verify(body.PublicKey,
                    $"mobile-connect\n{body.RequestId}\n{body.DeviceName}\n{body.AppVersion}\n{body.PeerId}\n{body.Timestamp.ToString(CultureInfo.InvariantCulture)}", body.Signature))
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_identity_pairing", "O pedido assinado do JMDroid é inválido ou expirou.");
                return;
            }
            if (body.PeerId == DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey))
            {
                await WriteErrorAsync(context, StatusCodes.Status409Conflict, "same_identity", "A identidade do aparelho não pode ser igual à identidade deste JMD.");
                return;
            }
            if (_pending.Count > 5000)
                foreach (var expired in _pending.Where(item => item.Value.State != "pending" || DateTimeOffset.UtcNow - item.Value.CreatedAt > TimeSpan.FromMinutes(5)).Take(1000))
                    _pending.TryRemove(expired.Key, out _);
            if (_pending.Values.Count(item => item.IdentityPeerId is not null && item.State == "pending") >= 64)
            {
                await WriteErrorAsync(context, StatusCodes.Status429TooManyRequests, "rate_limited", "Há pedidos de pareamento demais aguardando aprovação.");
                return;
            }

            var request = new PendingPairing(body.RequestId, string.Empty, body.DeviceName.Trim(), body.AppVersion.Trim(), body.PeerId, body.PublicKey);
            if (!_pending.TryAdd(request.Id, request))
            {
                await WriteErrorAsync(context, StatusCodes.Status409Conflict, "duplicate_request", "Este pedido de conexão já foi recebido.");
                return;
            }

            JmdroidPairedDevice? existing;
            lock (_requestLock) existing = _devices.FirstOrDefault(device => device.Id == body.PeerId);
            if (existing is not null && existing.PublicKey != body.PublicKey)
            {
                request.State = "denied";
                await WriteErrorAsync(context, StatusCodes.Status409Conflict, "identity_key_changed", "A chave deste JMDroid mudou. Remova o aparelho antigo e aprove o novo pareamento manualmente.");
                return;
            }
            if (existing is not null)
            {
                var identityChanged = false;
                lock (_requestLock)
                {
                    var current = _devices.FirstOrDefault(device => device.Id == body.PeerId);
                    if (current is null || current.PublicKey != body.PublicKey)
                    {
                        request.State = "denied";
                        identityChanged = true;
                    }
                    else IssueIdentityPairingApproval(request);
                }
                if (identityChanged)
                {
                    await WriteErrorAsync(context, StatusCodes.Status409Conflict, "identity_key_changed", "A chave deste JMDroid mudou durante a reconexão.");
                    return;
                }
                PairingRequestsChanged?.Invoke();
            }
            else PairingRequestsChanged?.Invoke();

            context.Response.StatusCode = request.State == "approved" ? StatusCodes.Status200OK : StatusCodes.Status202Accepted;
            await WriteIdentityPairingStateAsync(context, request);
        });

        app.MapGet("/api/v1/pairing/identity-requests/{requestId}", async context =>
        {
            var requestId = Convert.ToString(context.Request.RouteValues["requestId"]);
            if (requestId is null || !_pending.TryGetValue(requestId, out var request) || request.IdentityPeerId is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status404NotFound, "request_not_found", "Pedido de conexão inexistente ou expirado.");
                return;
            }
            if (request.State == "pending" && DateTimeOffset.UtcNow - request.CreatedAt > TimeSpan.FromMinutes(5))
                request.State = "expired";
            await WriteIdentityPairingStateAsync(context, request);
        });

        app.MapGet("/api/v1/pairing/requests/{requestId}", async context =>
        {
            var secret = context.Request.Headers["X-JMD-Pairing-Secret"].ToString();
            var session = _pairingSession;
            var requestId = Convert.ToString(context.Request.RouteValues["requestId"]);
            if (session is null || requestId is null || !FixedTimeTextEquals(secret, session.Secret) || !_pending.TryGetValue(requestId, out var request))
            {
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "unauthorized", "Pedido de pareamento inválido.");
                return;
            }

            if (request.State == "pending")
            {
                context.Response.StatusCode = StatusCodes.Status202Accepted;
                await context.Response.WriteAsJsonAsync(new
                {
                    state = "pending",
                    pollAfterMs = 1500,
                    computerName = Environment.MachineName
                }, JsonOptions, context.RequestAborted);
            }
            else if (request.State == "approved")
                await context.Response.WriteAsJsonAsync(new
                {
                    state = "approved",
                    deviceId = request.DeviceId,
                    accessToken = request.AccessToken,
                    computerName = Environment.MachineName
                }, JsonOptions, context.RequestAborted);
            else
            {
                var state = request.State;
                _pending.TryRemove(request.Id, out _);
                await context.Response.WriteAsJsonAsync(new { state, computerName = Environment.MachineName }, JsonOptions, context.RequestAborted);
            }
        });

        app.MapGet("/api/v1/commands", async context =>
        {
            if (!TryAuthenticate(context, out var device))
            {
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "unauthorized", "Token ausente ou inválido.");
                return;
            }
            if (await RateLimitAsync(context, device!.Id)) return;
            var query = context.Request.Query["q"].ToString().Trim();
            var includeUnavailable = bool.TryParse(context.Request.Query["includeUnavailable"], out var include) && include;
            var matches = FilterCommands(query, includeUnavailable);
            await context.Response.WriteAsJsonAsync(new { items = matches, count = matches.Count, query }, JsonOptions, context.RequestAborted);
        });

        async Task ExecuteCommandHandler(HttpContext context)
        {
            if (!TryAuthenticate(context, out var device))
            {
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "unauthorized", "Token ausente ou inválido.");
                return;
            }
            if (await RateLimitAsync(context, device!.Id)) return;
            var commandId = Convert.ToString(context.Request.RouteValues["commandId"]);
            if (string.IsNullOrWhiteSpace(commandId))
            {
                await WriteErrorAsync(context, StatusCodes.Status404NotFound, "command_not_found", "Comando inexistente.");
                return;
            }
            var command = _getCommands().FirstOrDefault(item => item.Id == commandId);
            if (command is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status404NotFound, "command_not_found", "Comando inexistente.");
                return;
            }
            if (!command.Available)
            {
                await WriteErrorAsync(context, StatusCodes.Status403Forbidden, "command_unavailable", command.UnavailableReason ?? "Comando não disponível remotamente.");
                return;
            }
            var body = await context.Request.ReadFromJsonAsync<ExecuteCommandRequest>(JsonOptions, context.RequestAborted);
            if (body is null || string.IsNullOrWhiteSpace(body.RequestId) || body.RequestId.Length > 80 || body.Input.ValueKind != JsonValueKind.Object)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Pedido de execução inválido.");
                return;
            }

            if (_executions.Count > 5000)
            {
                foreach (var cached in _executions.Where(item => item.Value.IsValueCreated && item.Value.Value.IsCompleted).Take(1000))
                    _executions.TryRemove(cached.Key, out _);
            }
            if (_executions.Count > 5000)
            {
                await WriteErrorAsync(context, StatusCodes.Status429TooManyRequests, "rate_limited", "A fila de execuções está cheia.");
                return;
            }
            var cacheKey = $"{device!.Id}:{body.RequestId}";
            var execution = _executions.GetOrAdd(cacheKey, _ => new Lazy<Task<JmdroidExecutionResult>>(
                () => commandId switch
                {
                    "screenShare" => StartScreenShareAsync(device, CancellationToken.None),
                    "desktopScreenShare" => StartDesktopScreenShareAsync(device, CancellationToken.None),
                    _ => _executeCommand(commandId, body.Input.Clone(), CancellationToken.None)
                },
                LazyThreadSafetyMode.ExecutionAndPublication));
            JmdroidExecutionResult result;
            try { result = await execution.Value; }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { return; }
            catch (Exception)
            {
                result = new JmdroidExecutionResult("failed", Error: "Falha ao executar o comando.");
            }
            await context.Response.WriteAsJsonAsync(new
            {
                requestId = body.RequestId,
                commandId,
                status = result.Status,
                result = result.Text is null ? null : new
                {
                    text = result.Text,
                    inputItemCount = result.InputItemCount,
                    outputItemCount = result.OutputItemCount
                },
                error = result.Error is null ? null : new { code = "invalid_input", message = result.Error }
            }, JsonOptions, context.RequestAborted);
        }
        app.MapPost("/api/v1/commands/{commandId}/execute", ExecuteCommandHandler);

        async Task<JmdroidPairedDevice?> AuthorizeTaskApiAsync(HttpContext context)
        {
            JmdroidPairedDevice? device;
            if (!TryAuthenticate(context, out device))
            {
                var peer = await AuthenticateDesktopPeerAsync(context);
                if (peer is null)
                {
                    await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "unauthorized", "Autenticação do dispositivo ausente ou inválida.");
                    return null;
                }
                device = new JmdroidPairedDevice { Id = peer.Id, Name = peer.Name };
            }
            if (await RateLimitAsync(context, device!.Id)) return null;
            return device;
        }

        app.MapGet("/api/v1/tasks", async context =>
        {
            if (await AuthorizeTaskApiAsync(context) is null) return;
            var status = context.Request.Query["status"].FirstOrDefault() ?? "open";
            try
            {
                var items = _todoTaskApi.GetTasks(status);
                await context.Response.WriteAsJsonAsync(new { items, count = items.Count, status }, JsonOptions, context.RequestAborted);
            }
            catch (ArgumentException exception)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", exception.Message);
            }
        });

        app.MapGet("/api/v1/tasks/{taskId}", async context =>
        {
            if (await AuthorizeTaskApiAsync(context) is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            var task = taskId is null ? null : _todoTaskApi.GetTask(taskId);
            if (task is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
                return;
            }
            await context.Response.WriteAsJsonAsync(task, JsonOptions, context.RequestAborted);
        });

        app.MapGet("/api/v1/tasks/{taskId}/history", async context =>
        {
            if (await AuthorizeTaskApiAsync(context) is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            var pageProvided = context.Request.Query.ContainsKey("page");
            var sizeProvided = context.Request.Query.ContainsKey("pageSize");
            var pageValid = int.TryParse(context.Request.Query["page"], out var page);
            var sizeValid = int.TryParse(context.Request.Query["pageSize"], out var pageSize);
            if (!pageProvided) page = 0;
            if (!sizeProvided) pageSize = 30;
            if ((pageProvided && !pageValid) || (sizeProvided && !sizeValid) || page < 0 || pageSize is < 1 or > 100)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Use page >= 0 e pageSize entre 1 e 100.");
                return;
            }
            var includeRecurrence = string.Equals(context.Request.Query["series"], "true", StringComparison.OrdinalIgnoreCase);
            var result = taskId is null ? null : _todoTaskApi.GetTaskHistoryForTask(taskId, page, pageSize, includeRecurrence);
            if (result is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
                return;
            }
            await context.Response.WriteAsJsonAsync(result, JsonOptions, context.RequestAborted);
        });

        app.MapPost("/api/v1/tasks", async context =>
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            var body = await ReadJsonBodyAsync<TodoTaskApiTaskInput>(context);
            if (body is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Informe os dados da tarefa.");
                return;
            }
            try
            {
                var task = _todoTaskApi.Create(body, "JMDroid", device.Name);
                context.Response.StatusCode = StatusCodes.Status201Created;
                context.Response.Headers.Location = $"/api/v1/tasks/{Uri.EscapeDataString(task.Id)}";
                await context.Response.WriteAsJsonAsync(task, JsonOptions, context.RequestAborted);
            }
            catch (ArgumentException exception)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", exception.Message);
            }
        });

        app.MapPost("/api/v1/tasks/import", async context =>
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            if (!context.Items.ContainsKey("JmdDesktopPeerAuthenticated"))
            {
                await WriteErrorAsync(context, StatusCodes.Status403Forbidden, "desktop_pairing_required", "A importação entre computadores exige um JMD pareado.");
                return;
            }
            var body = await ReadJsonBodyAsync<TodoTaskEntry>(context);
            if (body is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Informe os dados da tarefa a transferir.");
                return;
            }
            try
            {
                var task = _todoTaskApi.Import(body, "JMD Desktop", device.Name);
                context.Response.Headers.Location = $"/api/v1/tasks/{Uri.EscapeDataString(task.Id)}";
                await context.Response.WriteAsJsonAsync(task, JsonOptions, context.RequestAborted);
            }
            catch (ArgumentException exception)
            {
                await WriteErrorAsync(context, StatusCodes.Status409Conflict, "task_import_conflict", exception.Message);
            }
        });

        app.MapPut("/api/v1/tasks/{taskId}", async context =>
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            var body = await ReadJsonBodyAsync<TodoTaskApiTaskInput>(context);
            if (taskId is null || body is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Informe o identificador e os dados da tarefa.");
                return;
            }
            try
            {
                var task = _todoTaskApi.Update(taskId, body, "JMDroid", device.Name);
                if (task is null) await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
                else await context.Response.WriteAsJsonAsync(task, JsonOptions, context.RequestAborted);
            }
            catch (ArgumentException exception)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", exception.Message);
            }
        });

        app.MapPost("/api/v1/tasks/{taskId}/attachments", async context =>
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            var task = taskId is null ? null : _todoTaskApi.GetTask(taskId);
            if (task is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
                return;
            }

            var requestSizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (requestSizeFeature is { IsReadOnly: false }) requestSizeFeature.MaxRequestBodySize = MaxAttachmentUploadBytes;
            var contentType = context.Request.ContentType;
            if (!context.Request.HasFormContentType || contentType is null || !contentType.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Envie os anexos como multipart/form-data no campo files.");
                return;
            }

            var savedPaths = new List<string>();
            var attachmentsPersisted = false;
            try
            {
                var form = await context.Request.ReadFormAsync(context.RequestAborted);
                var files = form.Files;
                if (files.Count is < 1 or > MaxAttachmentUploadFiles)
                {
                    await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", $"Envie de 1 a {MaxAttachmentUploadFiles} arquivos.");
                    return;
                }
                if (files.Any(file => file.Length <= 0 || file.Length > MaxSingleAttachmentBytes) ||
                    files.Sum(file => file.Length) > MaxAttachmentUploadBytes - 1024 * 1024)
                {
                    await WriteErrorAsync(context, StatusCodes.Status413PayloadTooLarge, "attachment_too_large", "Cada arquivo deve ter até 20 MiB e o envio total até 24 MiB.");
                    return;
                }

                var configuredFolder = _getTaskAttachmentsFolder?.Invoke();
                var rootFolder = string.IsNullOrWhiteSpace(configuredFolder)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JMD", "TaskAttachments")
                    : configuredFolder;
                var taskFolder = Path.Combine(Path.GetFullPath(rootFolder),
                    task.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    $"Task-{Math.Max(0, task.TaskNumber):D6}");
                Directory.CreateDirectory(taskFolder);

                foreach (var file in files)
                {
                    var fileName = SanitizeUploadedFileName(file.FileName);
                    var destination = GetAvailableAttachmentPath(taskFolder, fileName);
                    savedPaths.Add(destination);
                    await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await file.CopyToAsync(output, context.RequestAborted);
                }

                var updated = _todoTaskApi.AddAttachments(task.Id, savedPaths, "JMDroid", device.Name);
                if (updated is null)
                {
                    foreach (var path in savedPaths) TryDeleteFile(path);
                    savedPaths.Clear();
                    await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
                    return;
                }
                attachmentsPersisted = true;
                await context.Response.WriteAsJsonAsync(new { task = updated, uploaded = savedPaths }, JsonOptions, context.RequestAborted);
            }
            catch (Microsoft.AspNetCore.Http.BadHttpRequestException exception)
            {
                if (!attachmentsPersisted) foreach (var path in savedPaths) TryDeleteFile(path);
                await WriteErrorAsync(context, StatusCodes.Status413PayloadTooLarge, "attachment_too_large", exception.Message);
            }
            catch (OperationCanceledException)
            {
                if (!attachmentsPersisted) foreach (var path in savedPaths) TryDeleteFile(path);
                throw;
            }
            catch (InvalidDataException exception)
            {
                if (!attachmentsPersisted) foreach (var path in savedPaths) TryDeleteFile(path);
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", exception.Message);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
            {
                if (!attachmentsPersisted) foreach (var path in savedPaths) TryDeleteFile(path);
                CriticalErrorLog.Write("Salvar anexo enviado pelo JMDroid", exception);
                await WriteErrorAsync(context, StatusCodes.Status500InternalServerError, "attachment_storage_failed", "Não foi possível salvar os anexos neste computador.");
            }
        });

        app.MapPut("/api/v1/tasks/{taskId}/checklist/{index:int}", async context =>
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            var body = await ReadJsonBodyAsync<TodoTaskApiChecklistCompletion>(context);
            if (taskId is null || body is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Informe o estado de conclusão da etapa.");
                return;
            }
            try
            {
                var task = _todoTaskApi.SetChecklistStep(taskId, Convert.ToInt32(context.Request.RouteValues["index"]), body.IsCompleted, "JMDroid", device.Name, body.SolutionDescription);
                if (task is null) await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
                else await context.Response.WriteAsJsonAsync(task, JsonOptions, context.RequestAborted);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", exception.Message);
            }
        });

        async Task SetTaskCompletionAsync(HttpContext context, bool completed)
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            var body = completed ? await ReadJsonBodyAsync<TodoTaskApiTaskCompletion>(context) : new TodoTaskApiTaskCompletion();
            var task = taskId is null ? null : _todoTaskApi.SetCompleted(taskId, completed, "JMDroid", device.Name, body?.SolutionDescription);
            if (task is null) await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
            else await context.Response.WriteAsJsonAsync(task, JsonOptions, context.RequestAborted);
        }
        app.MapPost("/api/v1/tasks/{taskId}/complete", context => SetTaskCompletionAsync(context, true));
        app.MapPost("/api/v1/tasks/{taskId}/reopen", context => SetTaskCompletionAsync(context, false));
        app.MapPost("/api/v1/tasks/{taskId}/skip", async context =>
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            try
            {
                var task = taskId is null ? null : _todoTaskApi.SetSkipped(taskId, "JMDroid", device.Name);
                if (task is null) await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
                else await context.Response.WriteAsJsonAsync(task, JsonOptions, context.RequestAborted);
            }
            catch (InvalidOperationException exception)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", exception.Message);
            }
        });

        app.MapPost("/api/v1/tasks/{taskId}/pause", async context =>
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            var body = context.Request.ContentLength == 0
                ? new TodoTaskApiPauseInput()
                : await ReadJsonBodyAsync<TodoTaskApiPauseInput>(context);
            if (body is null)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "O corpo da pausa não é um JSON válido.");
                return;
            }
            if (body.Reason is null || body.Responsible is null || body.Reason.Length > 1000 || body.Responsible.Length > 200)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Motivo ou responsável excede o tamanho permitido.");
                return;
            }
            try
            {
                var task = taskId is null ? null : _todoTaskApi.Pause(taskId, body.Reason, body.Responsible, "JMDroid", device.Name);
                if (task is null) await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
                else await context.Response.WriteAsJsonAsync(task, JsonOptions, context.RequestAborted);
            }
            catch (InvalidOperationException exception)
            {
                await WriteErrorAsync(context, StatusCodes.Status409Conflict, "task_state_conflict", exception.Message);
            }
        });

        app.MapPost("/api/v1/tasks/{taskId}/unpause", async context =>
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            var task = taskId is null ? null : _todoTaskApi.Unpause(taskId, "JMDroid", device.Name);
            if (task is null) await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
            else await context.Response.WriteAsJsonAsync(task, JsonOptions, context.RequestAborted);
        });

        app.MapDelete("/api/v1/tasks/{taskId}", async context =>
        {
            var device = await AuthorizeTaskApiAsync(context);
            if (device is null) return;
            var taskId = Convert.ToString(context.Request.RouteValues["taskId"]);
            var task = taskId is null ? null : _todoTaskApi.Delete(taskId, "JMDroid", device.Name);
            if (task is null) await WriteErrorAsync(context, StatusCodes.Status404NotFound, "task_not_found", "Tarefa inexistente.");
            else context.Response.StatusCode = StatusCodes.Status204NoContent;
        });

        app.MapGet("/api/v1/tasks/history", async context =>
        {
            if (await AuthorizeTaskApiAsync(context) is null) return;
            var query = context.Request.Query["q"].ToString().Trim();
            var pageProvided = context.Request.Query.ContainsKey("page");
            var sizeProvided = context.Request.Query.ContainsKey("pageSize");
            var pageValid = int.TryParse(context.Request.Query["page"], out var page);
            var sizeValid = int.TryParse(context.Request.Query["pageSize"], out var pageSize);
            if (!sizeProvided) pageSize = 30;
            if (query.Length > 200 || (pageProvided && !pageValid) ||
                (sizeProvided && !sizeValid) || page < 0 || pageSize is < 1 or > 100)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "Use page >= 0 e pageSize entre 1 e 100.");
                return;
            }
            try
            {
                var result = _todoTaskApi.GetTaskHistory(query, page, pageSize);
                await context.Response.WriteAsJsonAsync(result, JsonOptions, context.RequestAborted);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", exception.Message);
            }
        });

        app.Map("/api/v1/session", HandleSessionAsync);
    }

    private async Task HandleSessionAsync(HttpContext context)
    {
        if (!TryAuthenticate(context, out var device))
        {
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "unauthorized", "Token ausente ou inválido.");
            return;
        }
        if (!context.WebSockets.IsWebSocketRequest)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_input", "É necessário estabelecer uma sessão WebSocket.");
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        lock (_connectionLock)
            _activeConnections[device!.Id] = _activeConnections.TryGetValue(device.Id, out var current) ? current + 1 : 1;
        var sockets = _deviceSockets.GetOrAdd(device.Id, _ => new ConcurrentBag<WebSocket>());
        sockets.Add(socket);
        StateChanged?.Invoke();
        try
        {
            var ready = JsonSerializer.SerializeToUtf8Bytes(new { type = "session.ready", deviceId = device.Id, apiVersion = 1 }, JsonOptions);
            await SendSessionBytesAsync(socket, ready, context.RequestAborted);
            var buffer = new byte[64 * 1024];
            while (socket.State == WebSocketState.Open && !context.RequestAborted.IsCancellationRequested)
            {
                using var message = new MemoryStream();
                WebSocketMessageType? messageType = null;
                WebSocketReceiveResult received;
                do
                {
                    received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), context.RequestAborted);
                    if (received.MessageType == WebSocketMessageType.Close) break;
                    messageType ??= received.MessageType;
                    var maximum = messageType == WebSocketMessageType.Binary
                        ? JmdroidScreenSharePolicy.MaxFrameBytes
                        : 16 * 1024;
                    if (message.Length + received.Count > maximum)
                    {
                        await socket.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, "Screen share message too large", CancellationToken.None);
                        return;
                    }
                    message.Write(buffer, 0, received.Count);
                } while (!received.EndOfMessage);
                if (received.MessageType == WebSocketMessageType.Close) break;
                if (messageType == WebSocketMessageType.Binary)
                {
                    if (_screenShares.TryGetValue(device.Id, out var share) && ReferenceEquals(share.Socket, socket))
                    {
                        var frame = message.ToArray();
                        if (JmdroidScreenSharePolicy.IsValidJpegFrame(frame) && share.TryAcceptFrame(DateTimeOffset.UtcNow))
                            ScreenShareFrameReceived?.Invoke(device.Id, frame);
                    }
                }
                else if (messageType == WebSocketMessageType.Text)
                    HandleScreenShareControlMessage(device.Id, socket, message.ToArray());
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            if (_screenShares.TryGetValue(device.Id, out var share) && ReferenceEquals(share.Socket, socket))
            {
                _screenShares.TryRemove(device.Id, out _);
                ScreenShareEnded?.Invoke(device.Id, "A conexão com o Android foi encerrada.");
            }
            if (_desktopScreenShares.TryGetValue(device.Id, out var desktopShare) && ReferenceEquals(desktopShare.Socket, socket))
            {
                _desktopScreenShares.TryRemove(device.Id, out _);
                DesktopScreenShareEnded?.Invoke(device.Id, "A conexão com o Android foi encerrada.");
            }
            lock (_connectionLock)
            {
                if (_activeConnections.TryGetValue(device.Id, out var count))
                {
                    if (count <= 1) _activeConnections.TryRemove(device.Id, out _);
                    else _activeConnections[device.Id] = count - 1;
                }
            }
            if (socket.State == WebSocketState.Open)
            {
                try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Session ended", CancellationToken.None); }
                catch (WebSocketException) { }
            }
            StateChanged?.Invoke();
            ScheduleStopWhenIdle();
        }
    }

    private void HandleScreenShareControlMessage(string deviceId, WebSocket socket, byte[] message)
    {
        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;
            if (!root.TryGetProperty("type", out var typeValue) || typeValue.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("shareId", out var idValue) || idValue.ValueKind != JsonValueKind.String) return;
            var type = typeValue.GetString();

            if (_desktopScreenShares.TryGetValue(deviceId, out var desktopShare) && ReferenceEquals(desktopShare.Socket, socket) && idValue.GetString() == desktopShare.ShareId)
            {
                if (type == "desktop_screen_share.ready" &&
                    root.TryGetProperty("width", out var widthValue) && widthValue.TryGetInt32(out var width) &&
                    root.TryGetProperty("height", out var heightValue) && heightValue.TryGetInt32(out var height) &&
                    width > 0 && height > 0)
                {
                    var target = JmdroidScreenSharePolicy.FitDimensions(width, height, JmdroidScreenSharePolicy.DesktopToAndroidMaxDimension);
                    desktopShare.MarkReady();
                    DesktopScreenShareReady?.Invoke(deviceId, desktopShare.DeviceName, desktopShare.ShareId, target.Width, target.Height, desktopShare.MaxFps);
                }
                else if (type == "desktop_screen_share.stop")
                {
                    _desktopScreenShares.TryRemove(deviceId, out _);
                    _ = SendDesktopScreenShareStoppedSafelyAsync(socket, desktopShare.ShareId);
                    DesktopScreenShareEnded?.Invoke(deviceId, "O compartilhamento foi encerrado no Android.");
                }
                else if (type == "desktop_screen_share.viewport" &&
                    root.TryGetProperty("x", out var xValue) && xValue.TryGetDouble(out var x) &&
                    root.TryGetProperty("y", out var yValue) && yValue.TryGetDouble(out var y) &&
                    root.TryGetProperty("width", out var viewportWidthValue) && viewportWidthValue.TryGetDouble(out var viewportWidth) &&
                    root.TryGetProperty("height", out var viewportHeightValue) && viewportHeightValue.TryGetDouble(out var viewportHeight) &&
                    JmdroidScreenSharePolicy.TryCreateDesktopViewport(x, y, viewportWidth, viewportHeight, out var viewport))
                {
                    desktopShare.SetViewport(viewport);
                }
                else if (type is "desktop_screen_share.stopped" or "desktop_screen_share.error")
                {
                    var reason = root.TryGetProperty("message", out var messageValue) && messageValue.ValueKind == JsonValueKind.String
                        ? messageValue.GetString()
                        : null;
                    _desktopScreenShares.TryRemove(deviceId, out _);
                    DesktopScreenShareEnded?.Invoke(deviceId, string.IsNullOrWhiteSpace(reason)
                        ? "O compartilhamento da tela do computador foi encerrado no Android."
                        : reason);
                }
                return;
            }

            if (!_screenShares.TryGetValue(deviceId, out var share) || !ReferenceEquals(share.Socket, socket)) return;
            if (idValue.GetString() != share.ShareId) return;

            if (type == "screen_share.started")
                ScreenShareStatusChanged?.Invoke(deviceId, "Captura autorizada · aguardando o primeiro quadro…");
            else if (type == "screen_share.stopped")
            {
                _screenShares.TryRemove(deviceId, out _);
                ScreenShareEnded?.Invoke(deviceId, "O compartilhamento foi encerrado no Android.");
            }
            else if (type == "screen_share.error")
            {
                var reason = root.TryGetProperty("message", out var messageValue) && messageValue.ValueKind == JsonValueKind.String
                    ? messageValue.GetString()
                    : null;
                _screenShares.TryRemove(deviceId, out _);
                ScreenShareEnded?.Invoke(deviceId, string.IsNullOrWhiteSpace(reason)
                    ? "O Android não conseguiu iniciar o compartilhamento de tela."
                    : $"O Android não conseguiu iniciar o compartilhamento: {reason}");
            }
            else if (type == "screen_share.input_error")
            {
                var reason = root.TryGetProperty("message", out var messageValue) && messageValue.ValueKind == JsonValueKind.String
                    ? messageValue.GetString()
                    : null;
                ScreenShareStatusChanged?.Invoke(deviceId, string.IsNullOrWhiteSpace(reason)
                    ? "O Android não conseguiu executar a ação remota."
                    : $"O Android não conseguiu executar a ação remota: {reason}");
            }
            else if (type == "screen_share.text_result")
            {
                var success = root.TryGetProperty("success", out var successValue) && successValue.ValueKind == JsonValueKind.True;
                var reason = root.TryGetProperty("message", out var messageValue) && messageValue.ValueKind == JsonValueKind.String
                    ? messageValue.GetString()
                    : null;
                ScreenShareStatusChanged?.Invoke(deviceId, success
                    ? "Texto enviado ao Android."
                    : string.IsNullOrWhiteSpace(reason) ? "O Android não conseguiu inserir o texto." : reason);
            }
            else if (type == "screen_share.stop")
            {
                _screenShares.TryRemove(deviceId, out _);
                ScreenShareEnded?.Invoke(deviceId, "O compartilhamento foi encerrado no Android.");
            }
        }
        catch (JsonException) { }
    }

    private async Task SendSessionMessageAsync(WebSocket socket, object message, CancellationToken cancellationToken)
        => await SendSessionBytesAsync(socket, JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions), cancellationToken);

    private async Task SendDesktopScreenShareStoppedSafelyAsync(WebSocket socket, string shareId)
    {
        try { await SendSessionMessageAsync(socket, new { type = "desktop_screen_share.stopped", shareId }, CancellationToken.None); }
        catch (Exception exception) when (exception is WebSocketException or ObjectDisposedException or OperationCanceledException) { }
    }

    private async Task SendSessionBytesAsync(WebSocket socket, byte[] message, CancellationToken cancellationToken)
    {
        var sendLock = _socketSendLocks.GetValue(socket, _ => new SemaphoreSlim(1, 1));
        await sendLock.WaitAsync(cancellationToken);
        try
        {
            if (socket.State != WebSocketState.Open)
                throw new WebSocketException("A sessão WebSocket está desconectada.");
            await socket.SendAsync(message, WebSocketMessageType.Text, true, cancellationToken);
        }
        finally { sendLock.Release(); }
    }

    private IReadOnlyList<JmdroidCommandInfo> FilterCommands(string query, bool includeUnavailable)
    {
        var candidates = _getCommands().Where(item => includeUnavailable || item.Available || item.ShowWhenUnavailable);
        var matches = query.Length == 0
            ? candidates.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            : candidates
            .Select(command =>
            {
                var fields = new[] { command.Name, command.Description, command.Shortcut }.Concat(command.SearchTerms);
                var rank = fields.Any(value => string.Equals(value, query, StringComparison.CurrentCultureIgnoreCase)) ? 0
                    : fields.Any(value => value.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) ? 1 : 2;
                var visible = fields.Any(value => value.Contains(query, StringComparison.CurrentCultureIgnoreCase));
                return (Command: command, Rank: rank, Visible: visible);
            })
            .Where(item => item.Visible)
            .OrderBy(item => item.Rank)
            .ThenBy(item => item.Command.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(item => item.Command);
        return matches.Select(command => new JmdroidCommandInfo(
            command.Id,
            command.Name,
            command.Description,
            command.Shortcut,
            command.Available,
            command.UnavailableReason,
            command.Available ? command.InputSchema ?? new
            {
                type = "object",
                properties = new { text = new { type = "string", maxLength = 1_000_000 } },
                required = new[] { "text" }
            } : null,
            command.Icon,
            command.VoicePhrases ?? [])).ToArray();
    }

    private bool TryAuthenticate(HttpContext context, out JmdroidPairedDevice? device)
    {
        device = null;
        var auth = context.Request.Headers.Authorization.ToString();
        if (!auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        var token = auth[7..].Trim();
        if (token.Length is < 40 or > 256) return false;
        var hash = TokenHash(token);
        lock (_requestLock)
            device = _devices.FirstOrDefault(item => FixedTimeTextEquals(item.TokenSha256, hash));
        return device is not null;
    }

    private async Task<DesktopPairedPeer?> AuthenticateDesktopPeerAsync(HttpContext context)
    {
        var peerId = context.Request.Headers["X-JMD-Peer-Id"].ToString();
        var timestampText = context.Request.Headers["X-JMD-Timestamp"].ToString();
        var nonce = context.Request.Headers["X-JMD-Nonce"].ToString();
        var signature = context.Request.Headers["X-JMD-Signature"].ToString();
        if (peerId.Length != 64 || !long.TryParse(timestampText, out var timestamp) ||
            Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - timestamp) > 120 ||
            nonce.Length != 64 || nonce.Any(character => !Uri.IsHexDigit(character)) || string.IsNullOrWhiteSpace(signature)) return null;
        var remote = context.Connection.RemoteIpAddress;
        if (remote is null || !IsPrivateAddress(remote)) return null;
        var peer = _settings.DesktopPeers.FirstOrDefault(candidate => candidate.Id == peerId);
        if (peer is null || DesktopPeerIdentity.PeerId(peer.PublicKey) != peerId) return null;

        if (context.Request.Path.Value?.Contains("/attachments", StringComparison.OrdinalIgnoreCase) == true)
        {
            var sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = MaxAttachmentUploadBytes;
        }
        context.Request.EnableBuffering(bufferThreshold: 64 * 1024, bufferLimit: 32 * 1024 * 1024);
        await using var bodyBuffer = new MemoryStream();
        await context.Request.Body.CopyToAsync(bodyBuffer, context.RequestAborted);
        if (bodyBuffer.Length > 30 * 1024 * 1024) return null;
        context.Request.Body.Position = 0;
        var bodyHash = Convert.ToHexString(SHA256.HashData(bodyBuffer.GetBuffer().AsSpan(0, checked((int)bodyBuffer.Length))));
        var path = context.Request.Path + context.Request.QueryString;
        var signed = $"request\n{context.Request.Method}\n{path}\n{timestamp}\n{nonce}\n{bodyHash}";
        if (!DesktopPeerIdentity.Verify(peer.PublicKey, signed, signature)) return null;

        var now = DateTimeOffset.UtcNow;
        if (_desktopApiNonces.Count > 20_000)
            foreach (var expired in _desktopApiNonces.Where(item => item.Value < now).Take(5_000))
                _desktopApiNonces.TryRemove(expired.Key, out _);
        if (!_desktopApiNonces.TryAdd($"{peerId}:{nonce}", now.AddMinutes(3))) return null;
        context.Items["JmdDesktopPeerAuthenticated"] = true;
        return peer;
    }

    private async Task<bool> RateLimitAsync(HttpContext context, string deviceId)
    {
        var window = _deviceRates.GetOrAdd(deviceId, _ => new DeviceRateWindow());
        var now = DateTimeOffset.UtcNow;
        var limited = false;
        lock (window)
        {
            if (now - window.StartedAt >= TimeSpan.FromMinutes(1))
            {
                window.StartedAt = now;
                window.RequestCount = 0;
            }
            limited = ++window.RequestCount > 120;
        }
        if (!limited) return false;
        context.Response.Headers.RetryAfter = "60";
        await WriteErrorAsync(context, StatusCodes.Status429TooManyRequests, "rate_limited", "Limite de chamadas excedido; tente novamente em um minuto.");
        return true;
    }

    private static string SanitizeUploadedFileName(string fileName)
    {
        var name = Path.GetFileName((fileName ?? string.Empty).Replace('\\', '/')).Trim().Trim('.');
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        name = new string(name.Select(character => char.IsControl(character) || invalid.Contains(character) ? '_' : character).ToArray());
        if (string.IsNullOrWhiteSpace(name)) name = "anexo.bin";
        if (name.Length > 180)
        {
            var extension = Path.GetExtension(name);
            var stemLength = Math.Max(1, 180 - extension.Length);
            name = Path.GetFileNameWithoutExtension(name)[..Math.Min(stemLength, Path.GetFileNameWithoutExtension(name).Length)] + extension;
        }
        return name;
    }

    private static string GetAvailableAttachmentPath(string folder, string fileName)
    {
        var candidate = Path.Combine(folder, fileName);
        if (!File.Exists(candidate)) return candidate;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var suffix = 2; ; suffix++)
        {
            candidate = Path.Combine(folder, $"{stem} ({suffix}){extension}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void CancelIdleShutdown()
    {
        CancellationTokenSource? pending;
        lock (_idleStopLock)
        {
            pending = _idleStopCancellation;
            _idleStopCancellation = null;
        }
        pending?.Cancel();
    }

    private void ScheduleStopWhenIdle()
    {
        if (_pairingScreenOpen || ConnectedDeviceCount > 0 || PairedDevices.Count > 0 || _application is null) return;
        var cancellation = new CancellationTokenSource();
        lock (_idleStopLock)
        {
            _idleStopCancellation?.Cancel();
            _idleStopCancellation = cancellation;
        }
        _ = StopWhenIdleAfterGracePeriodAsync(cancellation);
    }

    private async Task StopWhenIdleAfterGracePeriodAsync(CancellationTokenSource cancellation)
    {
        var lockAcquired = false;
        try
        {
            await Task.Delay(IdleShutdownDelay, cancellation.Token);
            await _lifecycleLock.WaitAsync(cancellation.Token);
            lockAcquired = true;
            lock (_idleStopLock)
            {
                if (!ReferenceEquals(_idleStopCancellation, cancellation)) return;
                _idleStopCancellation = null;
            }
            await StopIfIdleAsync();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (lockAcquired) _lifecycleLock.Release();
            cancellation.Dispose();
        }
    }

    private async Task StopIfIdleAsync(bool force = false)
    {
        if ((!force && (_pairingScreenOpen || ConnectedDeviceCount > 0 || _keepAliveForNetworkDiscovery || PairedDevices.Count > 0)) || _application is null) return;
        var app = _application;
        _application = null;
        await StopUdpDiscoveryResponderAsync();
        _baseUrl = null;
        _listeningPort = 0;
        _httpDiagnosticPort = 0;
        _usesHttp = false;
        _listeningAddress = null;
        try { await app.StopAsync(); }
        finally
        {
            await app.DisposeAsync();
            _certificate?.Dispose();
            _certificate = null;
            _certificatePrivateKey?.Dispose();
            _certificatePrivateKey = null;
            StateChanged?.Invoke();
        }
    }

    private static bool IsPortUnavailable(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
            if (current is SocketException socketException &&
                socketException.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
                return true;
        return false;
    }

    private static int ReserveEphemeralPort(IPAddress address)
    {
        using var listener = new TcpListener(address, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static IReadOnlyList<JmdroidNetworkAddress> GetLanAddresses()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up &&
                           item.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .SelectMany(item =>
            {
                var properties = item.GetIPProperties();
                var hasIpv4Gateway = properties.GatewayAddresses.Any(gateway =>
                    gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any));
                var interfacePriority = item.NetworkInterfaceType switch
                {
                    NetworkInterfaceType.Wireless80211 => 300,
                    NetworkInterfaceType.Ethernet => 200,
                    _ => 0
                };
                var priority = (hasIpv4Gateway ? 100 : 0) + interfacePriority;
                return properties.UnicastAddresses
                    .Select(unicast => (Address: unicast.Address, Priority: priority, InterfaceName: item.Name));
            })
            .Where(candidate => candidate.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivateIpv4(candidate.Address))
            .OrderByDescending(candidate => candidate.Priority)
            .Select(candidate => new JmdroidNetworkAddress(candidate.InterfaceName, candidate.Address))
            .DistinctBy(candidate => candidate.Address)
            .ToArray();
    }

    private static IPAddress GetLanAddress()
    {
        return GetLanAddresses().Select(candidate => candidate.Address).FirstOrDefault()
               ?? throw new InvalidOperationException("Não encontrei um endereço IPv4 da rede local.");
    }

    private static bool IsPrivateIpv4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10 ||
               (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
               (bytes[0] == 192 && bytes[1] == 168);
    }

    private static (X509Certificate2 Certificate, RSA PrivateKey) CreateServerCertificate(IPAddress ipAddress)
    {
        var rsa = RSA.Create(2048);
        try
        {
            var request = new CertificateRequest("CN=JMD local API", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            foreach (var address in GetLanAddresses().Select(item => item.Address).Append(ipAddress).Distinct())
                names.AddIpAddress(address);
            names.AddIpAddress(IPAddress.Loopback);
            names.AddDnsName("localhost");
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            using var generatedCertificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
            var pfx = generatedCertificate.Export(X509ContentType.Pfx);
            try
            {
                // Materialize a separate ephemeral key handle for SslStream. This avoids relying
                // on the temporary key handle created by CertificateRequest on Windows.
                var serverCertificate = X509CertificateLoader.LoadPkcs12(
                    pfx,
                    (string?)null,
                    X509KeyStorageFlags.EphemeralKeySet);
                return (serverCertificate, rsa);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pfx);
            }
        }
        catch
        {
            rsa.Dispose();
            throw;
        }
    }

    private static string CreateSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private sealed class JmdroidLoggerProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new JmdroidLogger(categoryName);
        public void Dispose() { }
    }

    private sealed class JmdroidLogger(string categoryName) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning ||
            categoryName.StartsWith("Microsoft.AspNetCore.Server.Kestrel", StringComparison.Ordinal) && logLevel >= LogLevel.Debug;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var message = formatter(state, exception);
            if (exception is not null || logLevel >= LogLevel.Warning)
                CriticalErrorLog.Write($"JMDroid API · {categoryName} · evento {eventId.Id}", exception?.ToString() ?? message);
        }
    }

    private static bool FixedTimeTextEquals(string? left, string? right)
    {
        if (left is null || right is null) return false;
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length && CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private static bool IsPrivateAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        return address.AddressFamily == AddressFamily.InterNetwork &&
               (bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 || bytes[0] == 192 && bytes[1] == 168);
    }

    private static async Task<T?> ReadJsonBodyAsync<T>(HttpContext context)
    {
        try { return await context.Request.ReadFromJsonAsync<T>(JsonOptions, context.RequestAborted); }
        catch (JsonException) { return default; }
    }

    private async Task WriteIdentityPairingStateAsync(HttpContext context, PendingPairing request)
    {
        var serverPeerId = DesktopPeerIdentity.PeerId(_settings.DesktopIdentityPublicKey);
        var devicePeerId = request.IdentityPeerId!;
        var signed = MobilePairingStatePayload(request.Id, request.State, devicePeerId, serverPeerId, request.AccessToken);
        await context.Response.WriteAsJsonAsync(new
        {
            state = request.State,
            pollAfterMs = request.State == "pending" ? 1500 : (int?)null,
            requestId = request.Id,
            devicePeerId,
            deviceId = request.DeviceId,
            accessToken = request.AccessToken,
            serverPeerId,
            serverPublicKey = _settings.DesktopIdentityPublicKey,
            certificateSha256 = _certificate is null ? string.Empty : Convert.ToHexString(SHA256.HashData(_certificate.RawData)),
            signature = DesktopPeerIdentity.Sign(_settings, signed)
        }, JsonOptions, context.RequestAborted);
    }

    private static async Task WriteErrorAsync(HttpContext context, int status, string code, string message)
    {
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new { error = new { code, message } }, JsonOptions, context.RequestAborted);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        CancelIdleShutdown();
        foreach (var deviceId in _screenShares.Keys.ToArray())
            await StopScreenShareAsync(deviceId);
        foreach (var deviceId in _desktopScreenShares.Keys.ToArray())
            await StopDesktopScreenShareAsync(deviceId);
        await _lifecycleLock.WaitAsync();
        try
        {
            _pairingScreenOpen = false;
            if (_application is { } app)
            {
                _application = null;
                await StopUdpDiscoveryResponderAsync();
                try { await app.StopAsync(); }
                finally { await app.DisposeAsync(); }
            }
            _certificate?.Dispose();
            _certificate = null;
            _certificatePrivateKey?.Dispose();
            _certificatePrivateKey = null;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private sealed record PairingQrPayload(string Type, int Version, string BaseUrl, string CertificateSha256, string SessionId, string PairingSecret, DateTimeOffset ExpiresAt);
    private sealed record PairingClaim(string SessionId, string PairingSecret, string DeviceName, string AppVersion);
    private sealed record IdentityPairingClaim(string RequestId, string DeviceName, string AppVersion, string PeerId,
        string PublicKey, long Timestamp, string Signature);
    private sealed record DesktopConnectionClaim(string RequestId, string ComputerName, string PeerId, string PublicKey, int Port, string Scheme, long Timestamp, string Signature);
    private sealed record ExecuteCommandRequest(string RequestId, JsonElement Input);
    private sealed class ActiveScreenShare(string shareId, string deviceName, WebSocket socket, int maxFps)
    {
        private readonly JmdroidScreenShareFrameThrottle _frameThrottle = new(maxFps);
        private readonly object _inputLock = new();
        private DateTimeOffset _lastInput = DateTimeOffset.MinValue;

        public string ShareId { get; } = shareId;
        public string DeviceName { get; } = deviceName;
        public WebSocket Socket { get; } = socket;

        public bool TryAcceptFrame(DateTimeOffset now) => _frameThrottle.TryAccept(now);
        public bool TryAcceptInput(DateTimeOffset now)
        {
            lock (_inputLock)
            {
                if (now - _lastInput < JmdroidScreenShareInputPolicy.MinimumInputInterval) return false;
                _lastInput = now;
                return true;
            }
        }
    }
    private sealed class ActiveDesktopScreenShare(string shareId, string deviceName, WebSocket socket, int maxFps)
    {
        private int _isReady;
        private readonly object _viewportLock = new();
        private JmdroidScreenShareViewport _viewport = JmdroidScreenShareViewport.FullScreen;

        public string ShareId { get; } = shareId;
        public string DeviceName { get; } = deviceName;
        public WebSocket Socket { get; } = socket;
        public int MaxFps { get; } = maxFps;
        public bool IsReady => Volatile.Read(ref _isReady) == 1;
        public void MarkReady() => Volatile.Write(ref _isReady, 1);
        public JmdroidScreenShareViewport GetViewport()
        {
            lock (_viewportLock) return _viewport;
        }
        public void SetViewport(JmdroidScreenShareViewport viewport)
        {
            lock (_viewportLock) _viewport = viewport;
        }
    }
    private sealed class PairingSession(string id, string secret, DateTimeOffset expiresAt)
    {
        public string Id { get; } = id;
        public string Secret { get; } = secret;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public bool Claimed { get; set; }
    }

    private sealed class PendingPairing(string id, string sessionId, string deviceName, string appVersion,
        string? identityPeerId = null, string? identityPublicKey = null)
    {
        public string Id { get; } = id;
        public string SessionId { get; } = sessionId;
        public string DeviceName { get; } = deviceName;
        public string AppVersion { get; } = appVersion;
        public string? IdentityPeerId { get; } = identityPeerId;
        public string? IdentityPublicKey { get; } = identityPublicKey;
        public DateTimeOffset CreatedAt { get; } = DateTimeOffset.UtcNow;
        public string State { get; set; } = "pending";
        public string? DeviceId { get; set; }
        public string? AccessToken { get; set; }
    }

    private sealed class PendingDesktopConnection(string id, string computerName, string peerId, string publicKey,
        string remoteAddress, int remotePort, string scheme, DateTimeOffset createdAt)
    {
        public string Id { get; } = id;
        public string ComputerName { get; } = computerName;
        public string PeerId { get; } = peerId;
        public string PublicKey { get; } = publicKey;
        public string RemoteAddress { get; } = remoteAddress;
        public int RemotePort { get; } = remotePort;
        public string Scheme { get; } = scheme;
        public DateTimeOffset CreatedAt { get; } = createdAt;
        public string State { get; set; } = "pending";
        public string? ApprovalSignature { get; set; }
    }

    private sealed class DeviceRateWindow
    {
        public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
        public int RequestCount { get; set; }
    }
}
