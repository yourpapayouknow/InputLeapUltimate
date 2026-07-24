using System.Net;
using System.Net.Sockets;
using System.IO;
using InputLeap.Protocol;

namespace InputLeap.Core;

public enum SessionState { Disconnected, Connecting, Handshaking, Ready, Failed }

public sealed class ControlClient(string name, ControlTlsConfiguration? tls = null)
{
    private TcpClient? _client;
    private CancellationTokenSource? _cancel;
    public SessionState State { get; private set; } = SessionState.Disconnected;
    public ClientOptions Options { get; private set; } = new();
    public event Action<SessionState>? StateChanged;
    private void SetState(SessionState state) { State = state; StateChanged?.Invoke(state); }

    public async Task ConnectAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        await DisconnectAsync(); _cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); _client = new TcpClient(); SetState(SessionState.Connecting);
        try { await _client.ConnectAsync(host, port, _cancel.Token); SetState(SessionState.Handshaking); Stream stream = _client.GetStream(); if (tls is not null) stream = await TlsStream.AuthenticateClientAsync(stream, host, tls, _cancel.Token); _ = ReceiveAsync(stream, _cancel.Token); }
        catch { SetState(SessionState.Failed); throw; }
    }
    public Task DisconnectAsync() { _cancel?.Cancel(); _client?.Dispose(); _client = null; SetState(SessionState.Disconnected); return Task.CompletedTask; }
    private async Task ReceiveAsync(Stream stream, CancellationToken token)
    {
        var filter = new PacketStreamFilter(); var buffer = new byte[4096];
        try
        {
            while (!token.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer, token); if (read == 0) break; filter.Append(buffer.AsSpan(0, read));
                while (filter.PopNextPacket() is { } payload) await HandleAsync(Message.Decode(payload), stream, token);
            }
            if (!token.IsCancellationRequested) SetState(SessionState.Disconnected);
        }
        catch when (token.IsCancellationRequested) { }
        catch { SetState(SessionState.Failed); }
    }
    private async Task HandleAsync(Message message, Stream stream, CancellationToken token)
    {
        switch (message.Code)
        {
            case Message.HandshakeCode: await SendAsync(ControlWire.HelloBack(name), stream, token); break;
            case "QINF": await SendAsync(ControlWire.Info(1920, 1080), stream, token); break;
            case "DSOP": Options = new ClientOptions(ControlWire.ReadOptions(message)); SetState(SessionState.Ready); break;
        }
    }
    internal static Task SendAsync(Message message, Stream stream, CancellationToken token) => stream.WriteAsync(message.EncodeFramed(), token).AsTask();
}

public sealed class ControlServer(ControlTlsConfiguration? tls = null)
{
    private readonly Dictionary<Guid, TcpClient> _clients = [];
    private TcpListener? _listener; private CancellationTokenSource? _cancel;
    public SessionState State { get; private set; } = SessionState.Disconnected;
    public int ClientCount { get { lock (_clients) return _clients.Count; } }
    public event Action<SessionState>? StateChanged;
    private void SetState(SessionState state) { State = state; StateChanged?.Invoke(state); }

    public Task StartAsync(int port, CancellationToken cancellationToken = default)
    {
        _cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); _listener = new TcpListener(IPAddress.Loopback, port); _listener.Start(); SetState(SessionState.Connecting); _ = AcceptAsync(_cancel.Token); return Task.CompletedTask;
    }
    public Task StopAsync() { _cancel?.Cancel(); _listener?.Stop(); lock (_clients) { foreach (var client in _clients.Values) client.Dispose(); _clients.Clear(); } SetState(SessionState.Disconnected); return Task.CompletedTask; }
    private async Task AcceptAsync(CancellationToken token)
    {
        try { while (!token.IsCancellationRequested) { var client = await _listener!.AcceptTcpClientAsync(token); _ = ReceiveAsync(client, token); } }
        catch when (token.IsCancellationRequested) { } catch { SetState(SessionState.Failed); }
    }
    private async Task ReceiveAsync(TcpClient client, CancellationToken token)
    {
        var id = Guid.NewGuid(); lock (_clients) _clients[id] = client; Stream stream = client.GetStream(); if (tls is not null) stream = await TlsStream.AuthenticateServerAsync(stream, tls, token); var filter = new PacketStreamFilter(); var buffer = new byte[4096];
        try
        {
            SetState(SessionState.Handshaking); await ControlClient.SendAsync(ControlWire.Hello(), stream, token);
            while (!token.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer, token); if (read == 0) break; filter.Append(buffer.AsSpan(0, read));
                while (filter.PopNextPacket() is { } payload) await HandleAsync(Message.Decode(payload), stream, token);
            }
        }
        catch when (token.IsCancellationRequested) { } catch { SetState(SessionState.Failed); }
        finally { lock (_clients) _clients.Remove(id); client.Dispose(); if (!token.IsCancellationRequested && ClientCount == 0) SetState(SessionState.Connecting); }
    }
    private async Task HandleAsync(Message message, Stream stream, CancellationToken token)
    {
        switch (message.Code)
        {
            case Message.HandshakeCode when ControlWire.ReadHello(message).Name is not null: await ControlClient.SendAsync(ControlWire.QueryInfo(), stream, token); break;
            case "DINF": _ = ControlWire.ReadInfo(message); await ControlClient.SendAsync(ControlWire.InfoAck(), stream, token); await ControlClient.SendAsync(ControlWire.SetOptions([]), stream, token); SetState(SessionState.Ready); break;
        }
    }
}
