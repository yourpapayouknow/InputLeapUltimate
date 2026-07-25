using InputLeap.Protocol;
using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class IncomingFileTransferServiceTests
{
    [TestMethod]
    public void DirectoryZipBecomesOfferedDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N"));
        try
        {
            var source = Path.Combine(root, "Project"); Directory.CreateDirectory(source); File.WriteAllText(Path.Combine(source, "a.txt"), "ok");
            var archive = Path.Combine(root, "project.zip"); SafeDirectoryArchive.Create(source, archive);
            var item = new FileClipboardItem(Guid.NewGuid(), "Project", FileClipboardItemKind.Directory, 0, archiveFormat: FileClipboardArchiveFormat.Zip);
            var service = new IncomingFileTransferService(Path.Combine(root, "cache")); var directory = service.Complete(item, archive);
            Assert.AreEqual("ok", File.ReadAllText(Path.Combine(directory, "a.txt"))); service.Clean(item.Id); Assert.IsFalse(Directory.Exists(directory));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
