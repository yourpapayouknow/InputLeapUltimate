using InputLeap.Windows;
using InputLeap.Protocol;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class NativeClipboardListenerTests
{
    [TestMethod]
    public void SuppressedRemoteSequenceDoesNotReadDelayedFiles()
    {
        using var listener = new NativeClipboardListener(0);
        var reads = 0;

        listener.SuppressNextFileChange(41);
        var suppressed = listener.ReadChangedFiles(() => { reads++; return ["remote.txt"]; }, 41);
        var duplicate = listener.ReadChangedFiles(() => { reads++; return ["duplicate.txt"]; }, 41);
        var local = listener.ReadChangedFiles(() => { reads++; return ["local.txt"]; }, 42);

        Assert.IsNull(suppressed);
        Assert.IsNull(duplicate);
        CollectionAssert.AreEqual(new[] { "local.txt" }, local?.ToArray());
        Assert.AreEqual(1, reads);
    }

    [TestMethod]
    public void EmptyFileSnapshotDoesNotPublishFileChange()
    {
        using var listener = new NativeClipboardListener(0);
        var fileChanges = 0;
        listener.FilesChanged += _ => fileChanges++;

        listener.PublishChange(null, []);

        Assert.AreEqual(0, fileChanges);
    }

    [TestMethod]
    public void ImageSnapshotPublishesOnlyImage()
    {
        using var listener = new NativeClipboardListener(0); var textChanges = 0; var fileChanges = 0; ClipboardImage? received = null;
        listener.TextChanged += _ => textChanges++; listener.FilesChanged += _ => fileChanges++; listener.ImageChanged += image => received = image;
        var image = new ClipboardImage(ClipboardPayload.PngFormat, [1, 2, 3]); listener.PublishChange("fallback", [], image);
        Assert.AreSame(image, received); Assert.AreEqual(0, textChanges); Assert.AreEqual(0, fileChanges);
    }

    [TestMethod]
    public void FileSnapshotWinsOverImageAndText()
    {
        using var listener = new NativeClipboardListener(0); var textChanges = 0; var fileChanges = 0; var imageChanges = 0;
        listener.TextChanged += _ => textChanges++; listener.FilesChanged += _ => fileChanges++; listener.ImageChanged += _ => imageChanges++;
        listener.PublishChange("fallback", ["file.txt"], new ClipboardImage(ClipboardPayload.PngFormat, [1]));
        Assert.AreEqual(0, textChanges); Assert.AreEqual(1, fileChanges); Assert.AreEqual(0, imageChanges);
    }
}
