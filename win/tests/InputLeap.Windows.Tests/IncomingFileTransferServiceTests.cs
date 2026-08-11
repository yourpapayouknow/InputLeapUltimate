using System.IO.Compression;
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

    [TestMethod]
    public void FailedExtractionRemovesPartialDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var archive = Path.Combine(root, "duplicate.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create)) { zip.CreateEntry("Project/file.txt"); zip.CreateEntry("Project/file.txt"); }
            var item = new FileClipboardItem(Guid.NewGuid(), "Project", FileClipboardItemKind.Directory, 0, archiveFormat: FileClipboardArchiveFormat.Zip);
            var cache = Path.Combine(root, "cache"); Assert.Throws<IOException>(() => new IncomingFileTransferService(cache).Complete(item, archive));
            Assert.IsFalse(Directory.Exists(Path.Combine(cache, item.Id.ToString("N"))));
        }
        finally { Directory.Delete(root, true); }
    }
}
