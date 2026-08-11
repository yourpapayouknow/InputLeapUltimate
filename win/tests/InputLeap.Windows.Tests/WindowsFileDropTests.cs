using InputLeap.Protocol;
using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class WindowsFileDropTests
{
    [TestMethod]
    public void BuildsMetadataOfferWithoutReadingDirectoryPayload()
    {
        var root = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root); var file = Path.Combine(root, "a.txt"); File.WriteAllText(file, "abc"); var folder = Path.Combine(root, "Folder"); Directory.CreateDirectory(folder);
            var source = FileClipboardOfferSource.FromPaths([file, folder], Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"));
            Assert.HasCount(2, source.Offer.Items); Assert.AreEqual(FileClipboardItemKind.File, source.Offer.Items[0].Kind); Assert.AreEqual((ulong)3, source.Offer.Items[0].Size);
            Assert.AreEqual(FileClipboardArchiveFormat.Zip, source.Offer.Items[1].ArchiveFormat); Assert.AreEqual(folder, source.Paths[source.Offer.Items[1].Id]);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
