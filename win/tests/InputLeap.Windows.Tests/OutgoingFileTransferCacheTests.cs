using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class OutgoingFileTransferCacheTests
{
    [TestMethod]
    public void DirectoryZipIsCreatedOnlyAfterItsItemIsRequested()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N"));
        try
        {
            var directory = Path.Combine(root, "Project"); Directory.CreateDirectory(directory); File.WriteAllText(Path.Combine(directory, "a.txt"), "ok");
            var source = FileClipboardOfferSource.FromPaths([directory]); var cache = new OutgoingFileTransferCache(Path.Combine(root, "cache")); var item = source.Offer.Items.Single();
            Assert.IsFalse(Directory.Exists(Path.Combine(root, "cache")));
            var payload = cache.Prepare(source, item.Id);
            Assert.IsTrue(payload.IsArchive); Assert.IsTrue(File.Exists(payload.Path)); cache.Clean(item.Id); Assert.IsFalse(File.Exists(payload.Path));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [TestMethod]
    public void FailedArchiveCreationRemovesPartialCache()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N"));
        try
        {
            var directory = Path.Combine(root, "Project"); Directory.CreateDirectory(directory);
            var source = FileClipboardOfferSource.FromPaths([directory]); var item = source.Offer.Items.Single(); var cacheRoot = Path.Combine(root, "cache");
            var itemCache = Path.Combine(cacheRoot, item.Id.ToString("N")); Directory.CreateDirectory(itemCache); File.WriteAllText(Path.Combine(itemCache, "Project.zip"), "occupied");
            Assert.Throws<IOException>(() => new OutgoingFileTransferCache(cacheRoot).Prepare(source, item.Id));
            Assert.IsFalse(Directory.Exists(itemCache));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
