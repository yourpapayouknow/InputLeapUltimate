using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using InputLeap.Core;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class TlsStreamTests
{
    [TestMethod]
    public async Task MutuallyPinnedPeersHandshakeAndExchangeBytes()
    {
        using var serverCert = Certificate("server"); using var clientCert = Certificate("client");
        var serverConfig = new ControlTlsConfiguration(serverCert, [SHA256.HashData(clientCert.RawData)], true);
        var clientConfig = new ControlTlsConfiguration(clientCert, [SHA256.HashData(serverCert.RawData)], true);
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serverTask = Task.Run(async () => { try { using var socket = await listener.AcceptTcpClientAsync(); await using var tls = await TlsStream.AuthenticateServerAsync(socket.GetStream(), serverConfig, CancellationToken.None); var value = new byte[1]; await tls.ReadExactlyAsync(value); await tls.WriteAsync(value); return (Exception?)null; } catch (Exception error) { return error; } });
        using var client = new TcpClient(); await client.ConnectAsync("127.0.0.1", port);
        SslStream clientTls;
        try { clientTls = await TlsStream.AuthenticateClientAsync(client.GetStream(), "127.0.0.1", clientConfig, CancellationToken.None); }
        catch
        {
            var error = await serverTask;
            if (error is not null) throw error;
            throw;
        }
        await using (clientTls)
        {
            await clientTls.WriteAsync(new byte[] { 42 }); var echo = new byte[1]; await clientTls.ReadExactlyAsync(echo); Assert.AreEqual((byte)42, echo[0]); Assert.IsNull(await serverTask); listener.Stop();
        }
    }

    [TestMethod]
    public async Task PinnedTlsControlSessionsReachReady()
    {
        using var serverCert = Certificate("control-server"); using var clientCert = Certificate("control-client");
        var server = new ControlServer(new ControlTlsConfiguration(serverCert, [SHA256.HashData(clientCert.RawData)], true));
        var client = new ControlClient("tls-client", new ControlTlsConfiguration(clientCert, [SHA256.HashData(serverCert.RawData)], true));
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port);
        for (var i = 0; i < 50 && (server.State != SessionState.Ready || client.State != SessionState.Ready); i++) await Task.Delay(50);
        Assert.AreEqual(SessionState.Ready, server.State); Assert.AreEqual(SessionState.Ready, client.State);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task RejectedServerCertificateFailsWithoutReconnect()
    {
        using var serverCert = Certificate("control-server"); using var clientCert = Certificate("control-client");
        var server = new ControlServer(new ControlTlsConfiguration(serverCert, [SHA256.HashData(clientCert.RawData)], true));
        var client = new ControlClient("tls-client", new ControlTlsConfiguration(clientCert, [new byte[32]], true, _ => false));
        await server.StartAsync(0); await Assert.ThrowsAsync<System.Security.Authentication.AuthenticationException>(() => client.ConnectAsync("127.0.0.1", server.Port));
        Assert.AreEqual(SessionState.Failed, client.State); await Task.Delay(1200); Assert.AreEqual(SessionState.Failed, client.State);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    private static X509Certificate2 Certificate(string name)
    {
        using var key = RSA.Create(2048); var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var usages = new OidCollection { new("1.3.6.1.5.5.7.3.1"), new("1.3.6.1.5.5.7.3.2") };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, false));
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);
    }
}
