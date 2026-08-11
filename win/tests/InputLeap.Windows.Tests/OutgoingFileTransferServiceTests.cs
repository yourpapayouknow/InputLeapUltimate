using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using InputLeap.Core;
using InputLeap.Protocol;
using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
[SupportedOSPlatform("windows")]
public sealed class OutgoingFileTransferServiceTests
{
    [TestMethod]
    public async Task MatchingRequestStreamsOnlyOfferedFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        using var serverCertificate = Certificate("server"); using var clientCertificate = Certificate("client");
        try
        {
            var sourcePath = Path.Combine(root, "a.txt"); await File.WriteAllTextAsync(sourcePath, "payload"); var source = FileClipboardOfferSource.FromPaths([sourcePath]); var item = source.Offer.Items.Single();
            var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var receiver = new QuicFileTransferReceiver(Path.Combine(root, "incoming"), new ControlTlsConfiguration(serverCertificate, [SHA256.HashData(clientCertificate.RawData)], true), (_, path) => { received.TrySetResult(path); }); await receiver.StartAsync(0);
            var service = new OutgoingFileTransferService(source, new OutgoingFileTransferCache(Path.Combine(root, "cache")), new ControlTlsConfiguration(clientCertificate, [SHA256.HashData(serverCertificate.RawData)], true));
            await service.SendRequestedAsync(new FileClipboardRequest(source.Offer.Id, [item.Id]), "127.0.0.1", receiver.Port);
            Assert.AreEqual("payload", await File.ReadAllTextAsync(await received.Task.WaitAsync(TimeSpan.FromSeconds(5))));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [TestMethod]
    public async Task FailedItemDoesNotBlockRemainingFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        using var serverCertificate = Certificate("server"); using var clientCertificate = Certificate("client");
        try
        {
            var missing = Path.Combine(root, "missing.txt"); var good = Path.Combine(root, "good.txt"); await File.WriteAllTextAsync(missing, "gone"); await File.WriteAllTextAsync(good, "payload");
            var source = FileClipboardOfferSource.FromPaths([missing, good]); File.Delete(missing);
            var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var receiver = new QuicFileTransferReceiver(Path.Combine(root, "incoming"), new ControlTlsConfiguration(serverCertificate, [SHA256.HashData(clientCertificate.RawData)], true), (_, path) => received.TrySetResult(path)); await receiver.StartAsync(0);
            var service = new OutgoingFileTransferService(source, new OutgoingFileTransferCache(Path.Combine(root, "cache")), new ControlTlsConfiguration(clientCertificate, [SHA256.HashData(serverCertificate.RawData)], true));
            var failed = await service.SendRequestedAsync(new FileClipboardRequest(source.Offer.Id, source.Offer.Items.Select(item => item.Id).ToArray()), "127.0.0.1", receiver.Port);
            CollectionAssert.AreEqual(new[] { source.Offer.Items[0].Id }, failed.ToArray());
            Assert.AreEqual("payload", await File.ReadAllTextAsync(await received.Task.WaitAsync(TimeSpan.FromSeconds(5))));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static X509Certificate2 Certificate(string name)
    {
        using var key = RSA.Create(2048); var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1"), new("1.3.6.1.5.5.7.3.2") }, false)); using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);
    }
}
