using InputLeap.Protocol;

namespace InputLeap.Protocol.Tests;

[TestClass]
public sealed class ClipboardPayloadTests
{
    [TestMethod]
    public void OriginalTextAndImageFormatsAreByteExact()
    {
        CollectionAssert.AreEqual(
            new byte[] { 0,0,0,1, 0,0,0,0, 0,0,0,2, 72,105 },
            ClipboardPayload.Encode(new ClipboardSnapshot("Hi")));
        var bitmap = new ClipboardImage(ClipboardPayload.BitmapFormat, [40, 0, 0, 0, 1, 2, 3]);
        var decoded = ClipboardPayload.Decode(ClipboardPayload.Encode(new ClipboardSnapshot(Image: bitmap)));
        Assert.AreEqual(ClipboardPayload.BitmapFormat, decoded?.Image?.Format);
        CollectionAssert.AreEqual(bitmap.Data, decoded?.Image?.Data);
    }

    [TestMethod]
    public void LegacyFormatThreeRequiresExplicitOptIn()
    {
        var payload = ClipboardPayload.Encode(new ClipboardSnapshot("Legacy"), useLegacyNativeFormat: true);
        Assert.IsNull(ClipboardPayload.Decode(payload)?.Text);
        Assert.AreEqual("Legacy", ClipboardPayload.Decode(payload, allowLegacyNativeFormat: true)?.Text);
        Assert.AreEqual(ClipboardPayload.PngFormat, ClipboardPayload.Decode(payload)?.Image?.Format);
    }
}
