using InputLeap.Protocol;

namespace InputLeap.Protocol.Tests;

[TestClass]
public sealed class UnknownMessageTests
{
    [TestMethod]
    public void UnknownControlCodeIsRejected()
    {
        var error = Assert.Throws<ProtocolException>(() => Message.Decode("NOPE"u8.ToArray()));
        Assert.AreEqual(ProtocolErrorCode.UnknownMessageCode, error.Code);
    }
}
