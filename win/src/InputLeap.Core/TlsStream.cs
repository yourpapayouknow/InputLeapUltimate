using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace InputLeap.Core;

public static class TlsStream
{
    public static async Task<SslStream> AuthenticateClientAsync(Stream transport, string host, ControlTlsConfiguration configuration, CancellationToken token)
    {
        var stream = new SslStream(transport, false);
        await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = host,
            ClientCertificates = [configuration.Identity],
            RemoteCertificateValidationCallback = (_, certificate, _, _) => configuration.Trusts(certificate),
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
        }, token);
        return stream;
    }

    public static async Task<SslStream> AuthenticateServerAsync(Stream transport, ControlTlsConfiguration configuration, CancellationToken token)
    {
        var stream = new SslStream(transport, false);
        await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
        {
            ServerCertificate = configuration.Identity,
            ClientCertificateRequired = configuration.RequiresPeerAuthentication,
            RemoteCertificateValidationCallback = (_, certificate, _, _) => configuration.Trusts(certificate),
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
        }, token);
        return stream;
    }
}
