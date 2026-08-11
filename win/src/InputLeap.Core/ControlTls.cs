using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace InputLeap.Core;

public sealed class ControlTlsConfiguration
{
    public ControlTlsConfiguration(X509Certificate2 identity, IReadOnlyList<byte[]> trustedFingerprints, bool requiresPeerAuthentication, Func<byte[], bool>? trustUnrecognizedPeer = null)
    {
        if (trustedFingerprints.Any(x => x.Length != 32)) throw new ArgumentException("Trusted fingerprints must be SHA-256.", nameof(trustedFingerprints));
        if (requiresPeerAuthentication && trustedFingerprints.Count == 0 && trustUnrecognizedPeer is null) throw new InvalidOperationException("No trusted peer certificate is configured.");
        Identity = identity; TrustedFingerprints = trustedFingerprints; RequiresPeerAuthentication = requiresPeerAuthentication; TrustUnrecognizedPeer = trustUnrecognizedPeer;
    }
    public X509Certificate2 Identity { get; }
    public IReadOnlyList<byte[]> TrustedFingerprints { get; }
    public bool RequiresPeerAuthentication { get; }
    public Func<byte[], bool>? TrustUnrecognizedPeer { get; }
    public byte[] LocalFingerprint => SHA256.HashData(Identity.RawData);

    public bool Trusts(X509Certificate? certificate)
    {
        if (!RequiresPeerAuthentication) return true;
        if (certificate is null) return false;
        var actual = SHA256.HashData(certificate.GetRawCertData());
        return TrustedFingerprints.Any(x => CryptographicOperations.FixedTimeEquals(actual, x)) || TrustUnrecognizedPeer?.Invoke(actual) == true;
    }
    public static ControlTlsConfiguration FromPem(string pemPath, IReadOnlyList<byte[]> trustedFingerprints, bool requiresPeerAuthentication, Func<byte[], bool>? trustUnrecognizedPeer = null)
    {
        using var pem = X509Certificate2.CreateFromPemFile(pemPath);
        var identity = X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);
        return new(identity, trustedFingerprints, requiresPeerAuthentication, trustUnrecognizedPeer);
    }
}

public static class InputLeapFingerprints
{
    private static readonly object TrustGate = new();

    public static IReadOnlyList<byte[]> Read(string path)
    {
        var fingerprints = File.ReadLines(path).Select(line => line.Split(':', 3)).Where(parts => parts.Length == 3 && parts[0] == "v2" && parts[1] == "sha256").Select(parts => TryParse(parts[2])).Where(x => x is not null).Cast<byte[]>().ToArray();
        return fingerprints.Length == 0 ? throw new InvalidDataException("No valid SHA-256 fingerprint.") : fingerprints;
    }
    public static void Trust(string path, byte[] fingerprint)
    {
        if (fingerprint.Length != 32) throw new ArgumentException("Fingerprint must be SHA-256.", nameof(fingerprint));
        var line = $"v2:sha256:{Convert.ToHexStringLower(fingerprint)}";
        lock (TrustGate)
        {
            var existing = File.Exists(path) ? File.ReadAllText(path) : "";
            if (existing.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Contains(line, StringComparer.Ordinal)) return;
            var directory = Path.GetDirectoryName(path)!; Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                var separator = existing.Length == 0 || existing.EndsWith('\n') ? "" : Environment.NewLine;
                File.WriteAllText(temporary, existing + separator + line + Environment.NewLine);
                File.Move(temporary, path, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
    public static string Format(byte[] fingerprint) => fingerprint.Length == 32 ? Convert.ToHexString(fingerprint).Chunk(2).Select(x => new string(x)).Aggregate((a, b) => a + ":" + b) : throw new ArgumentException("Fingerprint must be SHA-256.");
    private static byte[]? TryParse(string value)
    {
        if (value.Length != 64) return null;
        try { return Convert.FromHexString(value); }
        catch (FormatException) { return null; }
    }
}
