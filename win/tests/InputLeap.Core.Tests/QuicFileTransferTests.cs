using System.Runtime.Versioning;
using System.Net.Quic;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Reflection;
using InputLeap.Core;

namespace InputLeap.Core.Tests;

[TestClass]
[SupportedOSPlatform("windows")]
public sealed class QuicFileTransferTests
{
    [TestMethod]
    public async Task MutualTlsLoopbackTransfersFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        using var serverCertificate = Certificate("quic-server"); using var clientCertificate = Certificate("quic-client");
        try
        {
            var source = Path.Combine(root, "source.txt"); await File.WriteAllTextAsync(source, "QUIC InputLeap");
            var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var receiver = new QuicFileTransferReceiver(Path.Combine(root, "incoming"), new ControlTlsConfiguration(serverCertificate, [SHA256.HashData(clientCertificate.RawData)], true), (_, path) => { received.TrySetResult(path); });
            await receiver.StartAsync(0);
            await QuicFileTransferSender.SendFileAsync(source, "127.0.0.1", receiver.Port, new ControlTlsConfiguration(clientCertificate, [SHA256.HashData(serverCertificate.RawData)], true));
            var destination = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(Path.Combine(root, "incoming", "source.txt"), destination);
            Assert.AreEqual("QUIC InputLeap", await File.ReadAllTextAsync(destination));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [TestMethod]
    public async Task OneIdentitySurvivesControlReconnectThenQuicTransfer()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        using var serverCertificate = Certificate("reuse-server"); using var clientCertificate = Certificate("reuse-client");
        var serverTls = new ControlTlsConfiguration(serverCertificate, [SHA256.HashData(clientCertificate.RawData)], true);
        var clientTls = new ControlTlsConfiguration(clientCertificate, [SHA256.HashData(serverCertificate.RawData)], true);
        var server = new ControlServer(serverTls);
        var client = new ControlClient("reuse-client", clientTls);
        try
        {
            await server.StartAsync(0);
            await client.ConnectAsync("127.0.0.1", server.Port); await WaitForReadyAsync(server, client);
            await client.DisconnectAsync();
            await client.ConnectAsync("127.0.0.1", server.Port); await WaitForReadyAsync(server, client);
            await client.DisconnectAsync(); await server.StopAsync();

            var source = Path.Combine(root, "source.txt"); await File.WriteAllTextAsync(source, "identity reuse");
            var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var receiver = new QuicFileTransferReceiver(Path.Combine(root, "incoming"), serverTls, (_, path) => received.TrySetResult(path));
            await receiver.StartAsync(0);
            await QuicFileTransferSender.SendFileAsync(source, "127.0.0.1", receiver.Port, clientTls);
            Assert.AreEqual("identity reuse", await File.ReadAllTextAsync(await received.Task.WaitAsync(TimeSpan.FromSeconds(5))));
        }
        finally
        {
            await client.DisconnectAsync(); await server.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task HashingLargeFileYieldsAndCanBeCancelled()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "large.bin");
            await using (var file = File.Create(source)) file.SetLength(512L * 1024 * 1024);
            using var cancellation = new CancellationTokenSource();
            var hashing = QuicFileWire.Sha256HexAsync(source, cancellation.Token);
            Assert.IsFalse(hashing.IsCompleted, "Hashing monopolized the caller.");
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(async () => await hashing);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [TestMethod]
    public void FileTransferPacingDelay()
    {
        var method = typeof(QuicFileTransferSender).GetMethod(
            "PacingDelay",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(method);
        Assert.AreEqual(
            TimeSpan.FromMilliseconds(100),
            method.Invoke(
                null,
                [60UL * 1024 * 1024, TimeSpan.FromMilliseconds(900)]));
        Assert.AreEqual(
            TimeSpan.Zero,
            method.Invoke(
                null,
                [60UL * 1024 * 1024, TimeSpan.FromSeconds(1)]));
    }

    [TestMethod]
    public async Task DelayedTransferUsesSeparateCache()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        using var serverCertificate = Certificate("quic-server"); using var clientCertificate = Certificate("quic-client");
        try
        {
            var source = Path.Combine(root, "source.txt"); await File.WriteAllTextAsync(source, "delayed");
            var transferId = Guid.NewGuid();
            var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var receiver = new QuicFileTransferReceiver(Path.Combine(root, "incoming"), new ControlTlsConfiguration(serverCertificate, [SHA256.HashData(clientCertificate.RawData)], true), (_, path) => received.TrySetResult(path), delayedCacheDirectory: Path.Combine(root, "cache"));
            await receiver.StartAsync(0);
            await QuicFileTransferSender.SendFileAsync(source, "127.0.0.1", receiver.Port, new ControlTlsConfiguration(clientCertificate, [SHA256.HashData(serverCertificate.RawData)], true), transferId);
            Assert.AreEqual(Path.Combine(root, "cache", transferId.ToString(), "source.txt"), await received.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [TestMethod]
    public async Task ReceiverRejectsOversizeOffer()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        using var serverCertificate = Certificate("quic-server"); using var clientCertificate = Certificate("quic-client");
        try
        {
            var source = Path.Combine(root, "source.txt"); await File.WriteAllTextAsync(source, "too large");
            await using var receiver = new QuicFileTransferReceiver(Path.Combine(root, "incoming"), new ControlTlsConfiguration(serverCertificate, [SHA256.HashData(clientCertificate.RawData)], true), maximumFileSize: 1);
            await receiver.StartAsync(0);
            await Assert.ThrowsAsync<InvalidDataException>(() => QuicFileTransferSender.SendFileAsync(source, "127.0.0.1", receiver.Port, new ControlTlsConfiguration(clientCertificate, [SHA256.HashData(serverCertificate.RawData)], true)));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [TestMethod]
    public async Task ReceiverRejectsAlternateDataStreamName()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        using var serverCertificate = Certificate("quic-server"); using var clientCertificate = Certificate("quic-client");
        try
        {
            var source = Path.Combine(root, "source.txt:stream"); await File.WriteAllTextAsync(source, "hidden");
            await using var receiver = new QuicFileTransferReceiver(Path.Combine(root, "incoming"), new ControlTlsConfiguration(serverCertificate, [SHA256.HashData(clientCertificate.RawData)], true));
            await receiver.StartAsync(0);
            await Assert.ThrowsAsync<InvalidDataException>(() => QuicFileTransferSender.SendFileAsync(source, "127.0.0.1", receiver.Port, new ControlTlsConfiguration(clientCertificate, [SHA256.HashData(serverCertificate.RawData)], true)));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [TestMethod]
    public async Task RejectedPeerDoesNotStopReceiver()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        using var serverCertificate = Certificate("quic-server"); using var trustedCertificate = Certificate("quic-trusted"); using var rejectedCertificate = Certificate("quic-rejected");
        try
        {
            var source = Path.Combine(root, "source.txt"); await File.WriteAllTextAsync(source, "trusted");
            var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var receiver = new QuicFileTransferReceiver(Path.Combine(root, "incoming"), new ControlTlsConfiguration(serverCertificate, [SHA256.HashData(trustedCertificate.RawData)], true), (_, path) => received.TrySetResult(path));
            await receiver.StartAsync(0);
            var rejected = false;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
            {
                try { await QuicFileTransferSender.SendFileAsync(source, "127.0.0.1", receiver.Port, new ControlTlsConfiguration(rejectedCertificate, [SHA256.HashData(serverCertificate.RawData)], true), token: timeout.Token); }
                catch (Exception error) when (error is AuthenticationException or QuicException or OperationCanceledException) { rejected = true; }
            }
            Assert.IsTrue(rejected);
            await QuicFileTransferSender.SendFileAsync(source, "127.0.0.1", receiver.Port, new ControlTlsConfiguration(trustedCertificate, [SHA256.HashData(serverCertificate.RawData)], true));
            Assert.AreEqual("trusted", await File.ReadAllTextAsync(await received.Task.WaitAsync(TimeSpan.FromSeconds(5))));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static X509Certificate2 Certificate(string name)
    {
        using var key = RSA.Create(2048); var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1"), new("1.3.6.1.5.5.7.3.2") }, false));
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);
    }

    private static async Task WaitForReadyAsync(ControlServer server, ControlClient client)
    {
        for (var i = 0; i < 50 && (server.State != SessionState.Ready || client.State != SessionState.Ready); i++) await Task.Delay(50);
        Assert.AreEqual(SessionState.Ready, server.State); Assert.AreEqual(SessionState.Ready, client.State);
    }
}
