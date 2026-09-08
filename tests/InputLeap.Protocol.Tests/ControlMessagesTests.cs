using InputLeap.Protocol;

namespace InputLeap.Protocol.Tests;

[TestClass]
public sealed class ControlMessagesTests
{
    [TestMethod]
    public void ClipboardMatchesSwiftControlLayout()
    {
        var message = ControlMessages.Clipboard(1, 0x01020304, 0, [0x41, 0x42]);
        CollectionAssert.AreEqual(new byte[] { 0x44, 0x43, 0x4c, 0x50, 1, 1, 2, 3, 4, 0, 0, 0, 0, 2, 0x41, 0x42 }, message.EncodePayload());
        Assert.IsTrue(ControlMessages.TryReadClipboard(message, out var data));
        CollectionAssert.AreEqual(new byte[] { 0x41, 0x42 }, data);
    }

    // 验证剪贴板图像可超过普通列表的一兆字节限制。
    [TestMethod]
    public void ClipboardImageCanUseControlFrameCapacity()
    {
        var image = new byte[ProtocolConstants.MaxListLength + 1];
        var payload = ClipboardPayload.Encode(new ClipboardSnapshot(Image: new(ClipboardPayload.PngFormat, image)));
        var message = ControlMessages.Clipboard(0, 1, 0, payload);

        Assert.IsTrue(ControlMessages.TryReadClipboard(message, out var received));
        Assert.AreEqual(image.Length, ClipboardPayload.Decode(received)?.Image?.Data.Length);
    }

    [TestMethod]
    public void TruncatedClipboardIsRejected()
    {
        Assert.IsFalse(ControlMessages.TryReadClipboard(new Message("DCLP", [0, 0, 0]), out _));
    }

    [TestMethod]
    public void FileClipboardUsesLengthPrefixedPayload()
    {
        var message = ControlMessages.FileClipboard([1, 2]);
        CollectionAssert.AreEqual(new byte[] { 0x44, 0x46, 0x43, 0x42, 0, 0, 0, 2, 1, 2 }, message.EncodePayload());
        Assert.IsTrue(ControlMessages.TryReadFileClipboard(message, out var data)); CollectionAssert.AreEqual(new byte[] { 1, 2 }, data);
    }
}
