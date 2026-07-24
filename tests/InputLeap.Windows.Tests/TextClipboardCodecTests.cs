using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class TextClipboardCodecTests
{
    [TestMethod]
    public void Utf8RoundTripsAndLegacyFormatsDecode()
    {
        Assert.AreEqual("Hello 输入", TextClipboardCodec.Decode(TextClipboardCodec.Encode("Hello 输入")));
        Assert.AreEqual("Hello", TextClipboardCodec.Decode([0,0,0,1, 0,0,0,1, 0,0,0,5, 72,101,108,108,111]));
        Assert.AreEqual("A", TextClipboardCodec.Decode([0,0,0,1, 0,0,0,2, 0,0,0,2, 0,65]));
    }
    [TestMethod]
    public void InvalidUtf16AndTruncatedPayloadAreRejected()
    {
        Assert.IsNull(TextClipboardCodec.Decode([0,0,0,1, 0,0,0,2, 0,0,0,3, 0,65,0]));
        Assert.IsNull(TextClipboardCodec.Decode([0,0,0,1]));
    }
}
