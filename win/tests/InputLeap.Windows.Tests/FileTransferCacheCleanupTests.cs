using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class FileTransferCacheCleanupTests
{
    [TestMethod]
    public void RemovesOnlyStaleTransferDirectories()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N"));
        try
        {
            var stale = Path.Combine(root, "incoming", "stale"); var fresh = Path.Combine(root, "incoming", "fresh"); Directory.CreateDirectory(stale); Directory.CreateDirectory(fresh);
            var now = DateTime.UtcNow; Directory.SetLastWriteTimeUtc(stale, now.AddDays(-8)); Directory.SetLastWriteTimeUtc(fresh, now.AddDays(-1));
            FileTransferCacheCleanup.CleanStale(root, TimeSpan.FromDays(7), now);
            Assert.IsFalse(Directory.Exists(stale)); Assert.IsTrue(Directory.Exists(fresh));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
