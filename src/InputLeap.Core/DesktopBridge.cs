using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace InputLeap.Core;

public sealed record DesktopBridgeMessage(string Type, byte[] Data);

public sealed class DesktopBridgeConnection(Stream stream) : IAsyncDisposable
{
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private int _disposed;
    public async Task SendAsync(DesktopBridgeMessage message, CancellationToken token = default)
    {
        var line = JsonSerializer.SerializeToUtf8Bytes(message);
        await _sendGate.WaitAsync(token); try { await stream.WriteAsync(line, token); await stream.WriteAsync("\n"u8.ToArray(), token); await stream.FlushAsync(token); } finally { _sendGate.Release(); }
    }
    public async Task ReadAsync(Func<DesktopBridgeMessage, Task> onMessage, CancellationToken token)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        while (!token.IsCancellationRequested && await reader.ReadLineAsync(token) is { } line)
            if (JsonSerializer.Deserialize<DesktopBridgeMessage>(line) is { } message) await onMessage(message);
    }
    public ValueTask DisposeAsync() { if (Interlocked.Exchange(ref _disposed, 1) != 0) return ValueTask.CompletedTask; _sendGate.Dispose(); return stream.DisposeAsync(); }
}

public static class DesktopBridge
{
    private const int IpcPort = 24802; // temporary legacy bridge; official daemon owns 24801
    private static readonly TcpListener Listener = new(IPAddress.Loopback, IpcPort);
    private static int _started;
    public static async Task<DesktopBridgeConnection> AcceptAsync(CancellationToken token)
    {
        if (Interlocked.Exchange(ref _started, 1) == 0) Listener.Start();
        return new DesktopBridgeConnection((await Listener.AcceptTcpClientAsync(token)).GetStream());
    }
    public static async Task<DesktopBridgeConnection> ConnectAsync(CancellationToken token)
    {
        var client = new TcpClient();
        try { await client.ConnectAsync(IPAddress.Loopback, IpcPort, token); return new DesktopBridgeConnection(client.GetStream()); } catch { client.Dispose(); throw; }
    }
}
