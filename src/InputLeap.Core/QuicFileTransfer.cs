using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.Versioning;
using System.Diagnostics;

namespace InputLeap.Core;

[SupportedOSPlatform("windows")]
public sealed class QuicFileTransferReceiver(string destinationDirectory, ControlTlsConfiguration tls, Action<Guid?, string>? received = null, ulong maximumFileSize = QuicFileMessage.MaximumFileSize, string? delayedCacheDirectory = null, Action<Exception>? failed = null) : IAsyncDisposable
{
    private static readonly SslApplicationProtocol Alpn = new(QuicFileMessage.ApplicationProtocol);
    private QuicListener? _listener;
    private CancellationTokenSource? _cancel;

    public int Port => (_listener?.LocalEndPoint as IPEndPoint)?.Port ?? 0;

    public async Task StartAsync(int port, CancellationToken cancellationToken = default)
    {
        _cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener = await QuicListener.ListenAsync(new QuicListenerOptions
        {
            ListenEndPoint = new IPEndPoint(IPAddress.Any, port), ApplicationProtocols = [Alpn],
            ConnectionOptionsCallback = (_, _, _) => new ValueTask<QuicServerConnectionOptions>(new QuicServerConnectionOptions
            {
                IdleTimeout = QuicFileMessage.IdleTimeout,
                DefaultCloseErrorCode = 0, DefaultStreamErrorCode = 0,
                // Advertise stream credit explicitly for Network.framework peers.
                MaxInboundBidirectionalStreams = 1, MaxInboundUnidirectionalStreams = 1,
                ServerAuthenticationOptions = ServerAuthentication(tls),
            }),
        }, _cancel.Token);
        _ = AcceptAsync(_cancel.Token);
    }

    public async ValueTask DisposeAsync()
    {
        _cancel?.Cancel(); if (_listener is not null) await _listener.DisposeAsync(); _cancel?.Dispose();
    }

    private async Task AcceptAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { var connection = await _listener!.AcceptConnectionAsync(token); _ = ReceiveSafelyAsync(connection, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception error) when (!token.IsCancellationRequested && error is QuicException or AuthenticationException) { failed?.Invoke(error); }
        }
    }

    /// <summary>Records failures while receiving one accepted QUIC connection.</summary>
    private async Task ReceiveSafelyAsync(QuicConnection connection, CancellationToken token)
    {
        try { await ReceiveAsync(connection, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { failed?.Invoke(error); }
    }

    private async Task ReceiveAsync(QuicConnection connection, CancellationToken token)
    {
        string? partial = null;
        try
        {
        await using (connection)
        await using (var stream = await connection.AcceptInboundStreamAsync(token))
        {
            var offer = await ReadAsync(stream, token);
            if (offer.Type != "offer" || offer.Manifest is not { Count: 1 } || offer.Manifest[0].FileSize > maximumFileSize) { await WriteAsync(stream, QuicFileMessage.Reject("Invalid offer"), token); return; }
            var item = offer.Manifest[0].Validate();
            var fileName = Path.GetFileName(item.FileName);
            if (string.IsNullOrEmpty(fileName) || fileName is "." or ".." || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { await WriteAsync(stream, QuicFileMessage.Reject("Unsafe file name"), token); return; }
            var directory = item.TransferId is { } transferId
                ? Path.Combine(delayedCacheDirectory ?? Path.Combine(destinationDirectory, ".inputleap-cache"), transferId.ToString())
                : destinationDirectory;
            Directory.CreateDirectory(directory);
            var destination = Path.Combine(directory, fileName); partial = Path.Combine(directory, $".inputleap_tmp_{Guid.NewGuid():N}");
            await WriteAsync(stream, QuicFileMessage.Accept(), token);
            ulong receivedSize = 0;
            await using (var output = File.Create(partial))
            {
                while (true)
                {
                    var message = await ReadAsync(stream, token);
                    if (message.Type == "chunk")
                    {
                        var next = QuicFileWire.NextReceivedSize(message.Offset, message.Data!.Length, receivedSize, item.FileSize);
                        if (next is null) throw new InvalidDataException("Invalid QUIC chunk.");
                        await output.WriteAsync(message.Data, token); receivedSize = next.Value; continue;
                    }
                    if (message.Type == "cancel") return;
                    if (message.Type != "complete" || receivedSize != item.FileSize || !string.Equals(message.Sha256, item.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Invalid QUIC completion.");
                    break;
                }
            }
            if (!string.Equals(await QuicFileWire.Sha256HexAsync(partial, token).ConfigureAwait(false), item.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("QUIC checksum mismatch.");
            File.Move(partial, destination, true); await WriteAsync(stream, QuicFileMessage.Complete(item.Sha256), token); received?.Invoke(item.TransferId, destination);
        }
        }
        finally { if (partial is not null && File.Exists(partial)) try { File.Delete(partial); } catch { } }
    }

    private static SslServerAuthenticationOptions ServerAuthentication(ControlTlsConfiguration configuration) => new()
    {
        ServerCertificate = configuration.Identity, ClientCertificateRequired = configuration.RequiresPeerAuthentication,
        RemoteCertificateValidationCallback = (_, certificate, _, _) => configuration.Trusts(certificate), CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
        EnabledSslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12, ApplicationProtocols = [Alpn],
    };

    internal static async Task<QuicFileMessage> ReadAsync(QuicStream stream, CancellationToken token)
    {
        var header = new byte[4]; await stream.ReadExactlyAsync(header, token); var length = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length is 0 or > QuicFileMessage.MaximumMessageSize) throw new InvalidDataException("Invalid QUIC message length.");
        var payload = new byte[length]; await stream.ReadExactlyAsync(payload, token); return QuicFileWire.Decode(payload);
    }

    internal static Task WriteAsync(QuicStream stream, QuicFileMessage message, CancellationToken token) => stream.WriteAsync(QuicFileWire.Frame(message), token).AsTask();
}

[SupportedOSPlatform("windows")]
public static class QuicFileTransferSender
{
    private static readonly SslApplicationProtocol Alpn = new(QuicFileMessage.ApplicationProtocol);
    internal const long MaximumBytesPerSecond = 60L * 1024 * 1024;
    internal const ulong PacingWindowBytes = 256 * 1024;

    internal static TimeSpan PacingDelay(ulong sentBytes, TimeSpan elapsed)
    {
        var target = TimeSpan.FromSeconds((double)sentBytes / MaximumBytesPerSecond);
        return target > elapsed ? target - elapsed : TimeSpan.Zero;
    }

    public static async Task SendFileAsync(string sourcePath, string host, int port, ControlTlsConfiguration tls, Guid? transferId = null, CancellationToken token = default)
    {
        var file = new FileInfo(sourcePath); if (!file.Exists) throw new FileNotFoundException("File transfer source not found.", sourcePath);
        if ((ulong)file.Length > QuicFileMessage.MaximumFileSize) throw new ArgumentException($"File too large (exceeds {QuicFileMessage.MaximumFileSize} bytes).");
        var manifest = new QuicFileManifest(file.Name, file.Name, (ulong)file.Length, await QuicFileWire.Sha256HexAsync(sourcePath, token).ConfigureAwait(false), transferId).Validate();
        await using var connection = await QuicConnection.ConnectAsync(new QuicClientConnectionOptions
        {
            RemoteEndPoint = new DnsEndPoint(host, port), IdleTimeout = QuicFileMessage.IdleTimeout, DefaultCloseErrorCode = 0, DefaultStreamErrorCode = 0,
            ClientAuthenticationOptions = new SslClientAuthenticationOptions
            {
                TargetHost = host, ClientCertificates = [tls.Identity], ApplicationProtocols = [Alpn],
                RemoteCertificateValidationCallback = (_, certificate, _, _) => tls.Trusts(certificate), CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                EnabledSslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12,
            },
        }, token);
        await using var stream = await connection.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, token);
        await QuicFileTransferReceiver.WriteAsync(stream, QuicFileMessage.Offer([manifest]), token);
        if ((await QuicFileTransferReceiver.ReadAsync(stream, token)).Type != "accept") throw new InvalidDataException("QUIC offer rejected.");
        await using var input = File.OpenRead(sourcePath); var buffer = new byte[QuicFileMessage.ChunkSize]; ulong offset = 0; var timer = Stopwatch.StartNew();
        for (var count = await input.ReadAsync(buffer, token); count > 0; count = await input.ReadAsync(buffer, token))
        {
            await QuicFileTransferReceiver.WriteAsync(stream, QuicFileMessage.Chunk(offset, buffer[..count]), token); offset += (ulong)count;
            if (offset % PacingWindowBytes == 0 || offset == manifest.FileSize)
            {
                var delay = PacingDelay(offset, timer.Elapsed);
                if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
            }
        }
        await QuicFileTransferReceiver.WriteAsync(stream, QuicFileMessage.Complete(manifest.Sha256), token);
        var acknowledgement = await QuicFileTransferReceiver.ReadAsync(stream, token);
        if (acknowledgement.Type != "complete" || !string.Equals(acknowledgement.Sha256, manifest.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("QUIC acknowledgement mismatch.");
    }
}
