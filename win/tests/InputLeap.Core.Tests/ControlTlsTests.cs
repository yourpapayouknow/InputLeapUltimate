using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using InputLeap.Core;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class ControlTlsTests
{
    [TestMethod]
    public void FingerprintsRoundTripAndPinCertificates()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()); var path = Path.Combine(directory, "trusted-servers.txt"); var fingerprint = SHA256.HashData([1, 2, 3]); var existing = SHA256.HashData([4, 5, 6]);
        Directory.CreateDirectory(directory); File.WriteAllText(path, $"v2:sha256:{Convert.ToHexStringLower(existing)}");
        InputLeapFingerprints.Trust(path, fingerprint); var stored = InputLeapFingerprints.Read(path); Assert.HasCount(2, stored); CollectionAssert.AreEqual(fingerprint, stored[1]); Directory.Delete(directory, true);
        using var cert = CreateCertificate(); var config = new ControlTlsConfiguration(cert, [SHA256.HashData(cert.RawData)], true);
        Assert.IsTrue(config.Trusts(cert)); Assert.IsFalse(config.Trusts(null)); Assert.AreEqual(95, InputLeapFingerprints.Format(fingerprint).Length);
        Assert.IsTrue(new ControlTlsConfiguration(cert, [], false).Trusts(null));
    }
    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(2048); var request = new CertificateRequest("CN=inputleap-test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1); return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }
}
