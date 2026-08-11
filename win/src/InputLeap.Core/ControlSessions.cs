using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using InputLeap.Protocol;

namespace InputLeap.Core;

public enum SessionState { Disconnected, Connecting, Handshaking, Ready, Failed }
public sealed record ControlPeer(string Name, string Host, ushort Width, ushort Height, ushort ProtocolMinor = 0);

public sealed class ControlClient(string name, ControlTlsConfiguration? tls = null, Func<(ushort Width, ushort Height)>? screenSize = null)
{
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private TcpClient? _client;
    private CancellationTokenSource? _cancel;
    private Stream? _stream;
    private string? _host;
    private int _port;
    private int _reconnecting;
    private int _negotiatedProtocolMinor = -1;
    public SessionState State { get; private set; } = SessionState.Disconnected;
    public ClientOptions Options { get; private set; } = new();
    public int? NegotiatedProtocolMinor => Volatile.Read(ref _negotiatedProtocolMinor) is var minor && minor >= 0 ? minor : null;
    public bool SupportsFileClipboard => Volatile.Read(ref _negotiatedProtocolMinor) >= ControlWire.FileClipboardMinor;
    public bool SupportsAtomicClipboard => Volatile.Read(ref _negotiatedProtocolMinor) >= ControlWire.AtomicClipboardMinor;
    public event Action<SessionState>? StateChanged;
    public event Action<byte[]>? ClipboardReceived;
    public event Action<FileClipboardMessage>? FileClipboardReceived;
    public event Action<Message>? InputReceived;
    private void SetState(SessionState state) { State = state; StateChanged?.Invoke(state); }

    public async Task ConnectAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        await DisconnectAsync(); while (Volatile.Read(ref _reconnecting) != 0) await Task.Delay(10, cancellationToken);
        _host = host; _port = port; _cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); _client = new TcpClient { NoDelay = true }; SetState(SessionState.Connecting);
        try
        {
            await _client.ConnectAsync(host, port, _cancel.Token); SetState(SessionState.Handshaking);
            Stream stream = _client.GetStream(); if (tls is not null) stream = await TlsStream.AuthenticateClientAsync(stream, host, tls, _cancel.Token);
            _stream = stream; _ = ReceiveAsync(stream, _cancel.Token);
        }
        catch (AuthenticationException) { _client?.Dispose(); _client = null; SetState(SessionState.Failed); throw; }
        catch when (_cancel?.IsCancellationRequested == true) { _client?.Dispose(); _client = null; SetState(SessionState.Disconnected); throw; }
        catch (Exception error) when (error is SocketException or IOException)
        {
            _client?.Dispose(); _client = null; SetState(SessionState.Connecting); _ = ReconnectAsync(_cancel!.Token);
        }
    }

    public Task SendAsync(Message message, CancellationToken cancellationToken = default)
        => message.Code == "DFCB" && !SupportsFileClipboard ? Task.CompletedTask
        : _stream is null ? Task.FromException(new InvalidOperationException("Control session is not connected."))
        : SendAsync(message, _stream, cancellationToken);

    public Task SendFileClipboardAsync(FileClipboardMessage message, CancellationToken cancellationToken = default)
        => SendAsync(ControlMessages.FileClipboard(message.Encode()), cancellationToken);

    public Task SendClipboardAsync(byte id, uint sequence, byte mark, byte[] data, CancellationToken cancellationToken = default)
        => SendAsync(ControlMessages.Clipboard(id, sequence, mark, data), cancellationToken);

    public Task DisconnectAsync()
    {
        _cancel?.Cancel(); _stream = null; _client?.Dispose(); _client = null; Interlocked.Exchange(ref _negotiatedProtocolMinor, -1); SetState(SessionState.Disconnected); return Task.CompletedTask;
    }

    private async Task ReceiveAsync(Stream stream, CancellationToken token)
    {
        var filter = new PacketStreamFilter(); var buffer = new byte[4096];
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var readCancel = CancellationTokenSource.CreateLinkedTokenSource(token);
                var pending = stream.ReadAsync(buffer, readCancel.Token).AsTask();
                var read = Options.HeartbeatRate is { } heartbeat ? await pending.WaitAsync(heartbeat + heartbeat + heartbeat, token) : await pending;
                if (read == 0) break; filter.Append(buffer.AsSpan(0, read));
                while (filter.PopNextPacket() is { } payload) await HandleAsync(Message.Decode(payload), stream, token);
            }
            if (!token.IsCancellationRequested) HandleConnectionLoss(stream, token);
        }
        catch when (token.IsCancellationRequested) { }
        catch { if (!token.IsCancellationRequested) HandleConnectionLoss(stream, token); }
    }

    private void HandleConnectionLoss(Stream stream, CancellationToken token)
    {
        if (!ReferenceEquals(_stream, stream)) return;
        _stream = null; stream.Dispose(); _client?.Dispose(); Interlocked.Exchange(ref _negotiatedProtocolMinor, -1); SetState(SessionState.Connecting); _ = ReconnectAsync(token);
    }

    private async Task HandleAsync(Message message, Stream stream, CancellationToken token)
    {
        switch (message.Code)
        {
            case Message.HandshakeCode:
                var hello = ControlWire.ReadHello(message);
                if (hello.Major != ControlWire.Major) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
                Interlocked.Exchange(ref _negotiatedProtocolMinor, Math.Min(hello.Minor, ControlWire.Minor));
                await SendAsync(ControlWire.HelloBack(name, ControlWire.Major, Math.Min(hello.Minor, ControlWire.Minor)), stream, token); break;
            case "QINF":
                var (width, height) = screenSize?.Invoke() ?? ((ushort)1920, (ushort)1080); await SendAsync(ControlWire.Info(width, height), stream, token); break;
            case "CIAK": break;
            case "CROP": Options = new ClientOptions(); break;
            case "DSOP":
                try { Options = new ClientOptions(ControlWire.ReadOptions(message)); }
                catch (ArgumentException) { FailSession(stream); break; }
                SetState(SessionState.Ready); break;
            case "CALV": await SendAsync(new Message("CALV", []), stream, token); await SendAsync(new Message("CNOP", []), stream, token); break;
            case "DCLP":
                if (!ControlMessages.TryReadClipboard(message, out var clipboardData)) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
                if (Volatile.Read(ref _negotiatedProtocolMinor) == ControlWire.FileClipboardMinor && ClipboardPayload.Decode(clipboardData, true) is { } legacySnapshot) clipboardData = ClipboardPayload.Encode(legacySnapshot);
                if (Options.ClipboardSharingEnabled && (Options.MaximumClipboardSize is not { } maximum || clipboardData.Length <= maximum)) ClipboardReceived?.Invoke(clipboardData);
                break;
            case "DFCB":
                if (!SupportsFileClipboard) break;
                if (!ControlMessages.TryDecodeFileClipboard(message, out var fileClipboard) || fileClipboard is null) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
                FileClipboardReceived?.Invoke(fileClipboard); break;
            case "CINN" or "DKDN" or "DKRP" or "DKUP" or "DMDN" or "DMUP" or "DMMV" or "DMRM" or "DMWM" or "COUT": InputReceived?.Invoke(message); break;
        }
    }

    private async Task SendAsync(Message message, Stream stream, CancellationToken token)
    {
        await _sendGate.WaitAsync(token);
        try { await stream.WriteAsync(message.EncodeFramed(), token); }
        finally { _sendGate.Release(); }
    }

    private void FailSession(Stream stream)
    {
        if (!ReferenceEquals(_stream, stream)) return;
        _stream = null; stream.Dispose(); _client?.Dispose(); Interlocked.Exchange(ref _negotiatedProtocolMinor, -1); SetState(SessionState.Failed);
    }

    private async Task ReconnectAsync(CancellationToken token)
    {
        if (Interlocked.Exchange(ref _reconnecting, 1) != 0 || _host is null) return;
        try
        {
            while (!token.IsCancellationRequested)
            {
                TcpClient? client = null;
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), token); client = new TcpClient { NoDelay = true }; SetState(SessionState.Connecting); await client.ConnectAsync(_host, _port, token);
                    Stream stream = client.GetStream(); if (tls is not null) stream = await TlsStream.AuthenticateClientAsync(stream, _host, tls, token);
                    _client?.Dispose(); _client = client; _stream = stream; Interlocked.Exchange(ref _negotiatedProtocolMinor, -1); SetState(SessionState.Handshaking); _ = ReceiveAsync(stream, token); return;
                }
                catch (OperationCanceledException) { return; }
                catch (AuthenticationException) { client?.Dispose(); SetState(SessionState.Failed); return; }
                catch { client?.Dispose(); SetState(SessionState.Connecting); }
            }
        }
        finally { Interlocked.Exchange(ref _reconnecting, 0); }
    }
}

public sealed class ControlServer(ControlTlsConfiguration? tls = null)
{
    private sealed class Peer(TcpClient client, Stream stream)
    {
        public TcpClient Client { get; } = client;
        public Stream Stream { get; } = stream;
        public SemaphoreSlim SendGate { get; } = new(1, 1);
        public string? Name { get; set; }
        public ushort Width { get; set; }
        public ushort Height { get; set; }
        public ushort? ProtocolMinor { get; set; }
        public string Host => ((IPEndPoint)Client.Client.RemoteEndPoint!).Address.ToString();
    }

    private readonly Dictionary<Guid, Peer> _clients = [];
    private readonly Dictionary<Guid, Guid> _fileOfferSources = [];
    private ScreenInputRouter? _inputRouter;
    private TcpListener? _listener;
    private CancellationTokenSource? _cancel;
    public SessionState State { get; private set; } = SessionState.Disconnected;
    public int Port => (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? 0;
    public int ClientCount { get { lock (_clients) return _clients.Count; } }
    public string? ActiveScreenName { get { lock (_clients) return _inputRouter?.ActiveScreenName; } }
    public bool IsInputRemote { get { lock (_clients) return _inputRouter is { IsLocal: false }; } }
    public IReadOnlyList<string> ClientNames { get { lock (_clients) return _clients.Values.Where(peer => peer.Name is not null).Select(peer => peer.Name!).ToArray(); } }
    public bool TryGetClientSize(string name, out ushort width, out ushort height)
    {
        lock (_clients)
        {
            var peer = _clients.Values.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            width = peer?.Width ?? 0; height = peer?.Height ?? 0; return peer is not null && width > 0 && height > 0;
        }
    }
    public bool TryGetActivePeer(out ControlPeer peer)
    {
        lock (_clients)
        {
            var name = _inputRouter is { IsLocal: false } router ? router.ActiveScreenName : null;
            var active = name is null ? null : _clients.Values.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            if (active?.Name is null) { peer = default!; return false; }
            peer = new ControlPeer(active.Name, active.Host, active.Width, active.Height, active.ProtocolMinor ?? 0); return true;
        }
    }
    public bool TryGetFileClipboardPeer(out ControlPeer peer)
    {
        lock (_clients)
        {
            var active = SelectedClipboardPeer();
            if (active is not { Name: { } peerName, ProtocolMinor: >= ControlWire.FileClipboardMinor }) { peer = default!; return false; }
            peer = new ControlPeer(peerName, active.Host, active.Width, active.Height, active.ProtocolMinor ?? 0); return true;
        }
    }
    public bool TryGetClipboardPeer(out ControlPeer peer)
    {
        lock (_clients)
        {
            var active = SelectedClipboardPeer();
            if (active?.Name is not { } peerName) { peer = default!; return false; }
            peer = new ControlPeer(peerName, active.Host, active.Width, active.Height, active.ProtocolMinor ?? 0); return true;
        }
    }
    public event Action<SessionState>? StateChanged;
    public event Action<byte[]>? ClipboardReceived;
    public event Action<FileClipboardMessage>? FileClipboardReceived;
    public event Action<ControlPeer, FileClipboardMessage>? FileClipboardReceivedFrom;
    public event Action<ControlPeer>? FileClipboardPeerDisconnected;
    private void SetState(SessionState state) { State = state; StateChanged?.Invoke(state); }

    public Task StartAsync(int port, CancellationToken cancellationToken = default)
    {
        _cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener = new TcpListener(IPAddress.Any, port); _listener.Start(); SetState(SessionState.Connecting); _ = AcceptAsync(_cancel.Token); return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _cancel?.Cancel(); _listener?.Stop(); lock (_clients) { foreach (var peer in _clients.Values) peer.Client.Dispose(); _clients.Clear(); _inputRouter?.ReturnToLocal(); }
        SetState(SessionState.Disconnected); return Task.CompletedTask;
    }

    public async Task BroadcastAsync(Message message, CancellationToken cancellationToken = default)
    {
        Peer[] peers; lock (_clients) peers = _clients.Values.Where(peer => message.Code != "DFCB" || peer.ProtocolMinor is >= ControlWire.FileClipboardMinor).ToArray();
        await Task.WhenAll(peers.Select(peer => TrySendAsync(peer, message, cancellationToken)));
    }

    public async Task<bool> SendToClientAsync(string name, Message message, CancellationToken cancellationToken = default)
    {
        Peer? peer; lock (_clients) peer = _clients.Values.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (peer is null || message.Code == "DFCB" && peer.ProtocolMinor is not >= ControlWire.FileClipboardMinor) return false;
        return await TrySendAsync(peer, message, cancellationToken);
    }

    public Task<bool> SendFileClipboardToClientAsync(string name, FileClipboardMessage message, CancellationToken cancellationToken = default)
        => SendToClientAsync(name, ControlMessages.FileClipboard(message.Encode()), cancellationToken);

    public Task<bool> SendClipboardToClientAsync(string name, byte id, uint sequence, byte mark, byte[] data, CancellationToken cancellationToken = default)
        => SendToClientAsync(name, ControlMessages.Clipboard(id, sequence, mark, data), cancellationToken);

    public async Task<bool> SendFileClipboardRequestToSourceAsync(FileClipboardRequest request, CancellationToken cancellationToken = default)
    {
        Peer? peer;
        lock (_clients) peer = _fileOfferSources.TryGetValue(request.OfferId, out var sourceId) && _clients.TryGetValue(sourceId, out var source) ? source : null;
        if (peer?.ProtocolMinor is not >= ControlWire.FileClipboardMinor) return false;
        return await TrySendAsync(peer, ControlMessages.FileClipboard(FileClipboardMessage.FromRequest(request).Encode()), cancellationToken);
    }

    public void ConfigureInputRouting(ServerScreenLayout layout) { lock (_clients) _inputRouter = new ScreenInputRouter(layout); }
    public bool SwitchActiveScreen(ScreenDirection direction) { lock (_clients) return _inputRouter?.Switch(direction) == true; }
    public ScreenPointerRoute? EnterRemoteScreen(ScreenDirection direction, int sourceX, int sourceY, int sourceOriginX, int sourceOriginY, int sourceWidth, int sourceHeight)
    {
        lock (_clients) return _inputRouter?.EnterRemote(direction, sourceX, sourceY, sourceOriginX, sourceOriginY, sourceWidth, sourceHeight, ScreenSize);
    }
    public ScreenPointerRoute? MoveRemotePointer(int deltaX, int deltaY, int localOriginX, int localOriginY, int localWidth, int localHeight)
    {
        lock (_clients) return _inputRouter?.MoveRemote(deltaX, deltaY, localOriginX, localOriginY, localWidth, localHeight, ScreenSize);
    }
    public void ReturnInputToLocal() { lock (_clients) _inputRouter?.ReturnToLocal(); }
    public async Task ReturnInputToLocalAsync(CancellationToken cancellationToken = default)
    {
        string? active;
        lock (_clients) { active = _inputRouter is { IsLocal: false } router ? router.ActiveScreenName : null; _inputRouter?.ReturnToLocal(); }
        if (active is not null) await SendToClientAsync(active, new Message("COUT", []), cancellationToken);
    }
    public Task<bool> SendToActiveClientAsync(Message message, CancellationToken cancellationToken = default)
    {
        string? active; lock (_clients) active = _inputRouter is { IsLocal: false } router ? router.ActiveScreenName : null;
        return active is null ? Task.FromResult(false) : SendToClientAsync(active, message, cancellationToken);
    }

    private (int Width, int Height)? ScreenSize(string name)
        => TryGetClientSize(name, out var width, out var height) ? (width, height) : null;

    private Peer? SelectedClipboardPeer()
    {
        var name = _inputRouter is { IsLocal: false } router ? router.ActiveScreenName : null;
        return name is null ? (_clients.Count == 1 ? _clients.Values.First() : null) : _clients.Values.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private async Task AcceptAsync(CancellationToken token)
    {
        try { while (!token.IsCancellationRequested) { var client = await _listener!.AcceptTcpClientAsync(token); client.NoDelay = true; _ = ReceiveAsync(client, token); } }
        catch when (token.IsCancellationRequested) { }
        catch { SetState(SessionState.Failed); }
    }

    private async Task ReceiveAsync(TcpClient client, CancellationToken token)
    {
        var id = Guid.NewGuid(); Peer? peer = null;
        try
        {
            Stream stream = client.GetStream(); if (tls is not null) stream = await TlsStream.AuthenticateServerAsync(stream, tls, token);
            peer = new Peer(client, stream); lock (_clients) _clients[id] = peer;
            var filter = new PacketStreamFilter(); var buffer = new byte[4096]; SetState(SessionState.Handshaking); await SendAsync(peer, ControlWire.Hello(), token);
            while (!token.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer, token); if (read == 0) break; filter.Append(buffer.AsSpan(0, read));
                while (filter.PopNextPacket() is { } payload) await HandleAsync(id, Message.Decode(payload), peer, token);
            }
        }
        catch when (token.IsCancellationRequested) { }
        catch { }
        finally
        {
            var disconnectedFilePeer = !token.IsCancellationRequested && peer is { Name: { } peerName, ProtocolMinor: >= ControlWire.FileClipboardMinor } ? new ControlPeer(peerName, peer.Host, peer.Width, peer.Height, peer.ProtocolMinor ?? 0) : null;
            lock (_clients)
            {
                _clients.Remove(id); foreach (var offer in _fileOfferSources.Where(pair => pair.Value == id).Select(pair => pair.Key).ToArray()) _fileOfferSources.Remove(offer);
                if (peer?.Name is { } name && _inputRouter is { IsLocal: false } router && string.Equals(router.ActiveScreenName, name, StringComparison.OrdinalIgnoreCase)) router.ReturnToLocal();
            }
            client.Dispose(); peer?.SendGate.Dispose();
            if (disconnectedFilePeer is not null) FileClipboardPeerDisconnected?.Invoke(disconnectedFilePeer);
            if (!token.IsCancellationRequested && ClientCount == 0) SetState(SessionState.Connecting);
        }
    }

    private async Task HandleAsync(Guid sourceId, Message message, Peer peer, CancellationToken token)
    {
        switch (message.Code)
        {
            case Message.HandshakeCode:
                var hello = ControlWire.ReadHello(message);
                if (hello.Name is null || hello.Major != ControlWire.Major) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
                peer.Name = hello.Name; peer.ProtocolMinor = Math.Min(hello.Minor, ControlWire.Minor); await SendAsync(peer, ControlWire.QueryInfo(), token); break;
            case "DINF":
                var info = ControlWire.ReadInfo(message); peer.Width = Math.Max((ushort)1, info.Width); peer.Height = Math.Max((ushort)1, info.Height); await SendAsync(peer, ControlWire.InfoAck(), token); await SendAsync(peer, ControlWire.SetOptions([]), token); SetState(SessionState.Ready); break;
            case "DCLP":
                if (!ControlMessages.TryReadClipboard(message, out var clipboardData)) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
                var snapshot = ClipboardPayload.Decode(clipboardData, peer.ProtocolMinor == ControlWire.FileClipboardMinor);
                if (snapshot?.FileOffer is { } atomicOffer) lock (_clients) _fileOfferSources[atomicOffer.Id] = sourceId;
                if (peer.ProtocolMinor == ControlWire.FileClipboardMinor && snapshot is not null) clipboardData = ClipboardPayload.Encode(snapshot);
                ClipboardReceived?.Invoke(clipboardData); await BroadcastExceptAsync(sourceId, message, token); break;
            case "DFCB":
                if (peer.ProtocolMinor is not >= ControlWire.FileClipboardMinor) break;
                if (!ControlMessages.TryDecodeFileClipboard(message, out var fileClipboard) || fileClipboard is null) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
                if (fileClipboard.Type == "offer" && fileClipboard.Offer is { } offer) lock (_clients) _fileOfferSources[offer.Id] = sourceId;
                FileClipboardReceived?.Invoke(fileClipboard); if (peer.Name is not null) FileClipboardReceivedFrom?.Invoke(new ControlPeer(peer.Name, peer.Host, peer.Width, peer.Height, peer.ProtocolMinor ?? 0), fileClipboard); break;
        }
    }

    private async Task BroadcastExceptAsync(Guid sourceId, Message message, CancellationToken token)
    {
        Peer[] peers; lock (_clients) peers = _clients.Where(pair => pair.Key != sourceId && (message.Code != "DFCB" || pair.Value.ProtocolMinor is >= ControlWire.FileClipboardMinor)).Select(pair => pair.Value).ToArray();
        await Task.WhenAll(peers.Select(peer => TrySendAsync(peer, message, token)));
    }

    private static async Task<bool> TrySendAsync(Peer peer, Message message, CancellationToken token)
    {
        try { await SendAsync(peer, message, token); return true; }
        catch (IOException) when (!token.IsCancellationRequested) { return false; }
        catch (ObjectDisposedException) when (!token.IsCancellationRequested) { return false; }
    }

    private static async Task SendAsync(Peer peer, Message message, CancellationToken token)
    {
        await peer.SendGate.WaitAsync(token);
        try { await peer.Stream.WriteAsync(message.EncodeFramed(), token); }
        finally { peer.SendGate.Release(); }
    }
}
