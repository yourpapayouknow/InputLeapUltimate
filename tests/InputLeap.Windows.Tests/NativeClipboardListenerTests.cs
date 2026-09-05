using System.Runtime.InteropServices;
using InputLeap.Windows;
using InputLeap.Protocol;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class NativeClipboardListenerTests
{
    [TestMethod]
    public void InvalidWindowCannotAttachClipboardListener()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var listener = new NativeClipboardListener(0);
        Assert.IsFalse(listener.Attach());
    }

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
    public void RegisteredPngWinsWhenDibIsAlsoAvailable()
    {
        Assert.AreEqual(WindowsImageClipboard.PreferredFormat(true, true), WindowsImageClipboard.PreferredFormat(true, false));
        Assert.AreEqual(WindowsImageClipboard.PreferredFormat(false, true), WindowsImageClipboard.PreferredFormat(false, true));
        Assert.AreNotEqual(WindowsImageClipboard.PreferredFormat(true, true), WindowsImageClipboard.PreferredFormat(false, true));
    }

    private sealed class NativeClipboardTestData : IDisposable
    {
        private readonly List<nint> _handles = [];
        public NativeClipboardTestData() { Assert.IsTrue(OpenClipboard(0)); Assert.IsTrue(EmptyClipboard()); }
        public void Open() => Assert.IsTrue(OpenClipboard(0));
        public uint Register(string name) => RegisterClipboardFormat(name);
        public void Set(uint format, byte[] data)
        {
            var handle = GlobalAlloc(2, (nuint)data.Length); _handles.Add(handle);
            var pointer = GlobalLock(handle); Marshal.Copy(data, 0, pointer, data.Length); GlobalUnlock(handle);
            Assert.AreNotEqual(0, SetClipboardData(format, handle)); _handles.Remove(handle);
        }
        public void Release() => CloseClipboard();
        public void Dispose()
        {
            var opened = false;
            for (var attempt = 0; attempt < 10 && !(opened = OpenClipboard(0)); attempt++) Thread.Sleep(25);
            if (!opened) Assert.Fail("Could not reopen test clipboard for cleanup.");
            if (!EmptyClipboard()) Assert.Fail("Could not clear test clipboard.");
            CloseClipboard();
            foreach (var handle in _handles) GlobalFree(handle);
        }
        [DllImport("user32.dll")] static extern bool OpenClipboard(nint owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")] static extern nint SetClipboardData(uint format, nint memory);
        [DllImport("kernel32.dll")] static extern nint GlobalAlloc(uint flags, nuint bytes);
        [DllImport("kernel32.dll")] static extern nint GlobalLock(nint memory);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint memory);
        [DllImport("kernel32.dll")] static extern nint GlobalFree(nint memory);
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

    [TestMethod]
    public void WindowsImageClipboardReadWritePngWorks()
    {
        var testPng = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 };
        var image = new ClipboardImage(ClipboardPayload.PngFormat, testPng);
        Assert.IsTrue(WindowsImageClipboard.SetImage(image));
        var retrieved = WindowsImageClipboard.GetImage();
        Assert.IsNotNull(retrieved);
        Assert.AreEqual(ClipboardPayload.PngFormat, retrieved.Format);
        CollectionAssert.AreEqual(testPng, retrieved.Data);
    }
}
