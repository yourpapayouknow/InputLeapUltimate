using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class CapturedInputMessageMapperTests
{
    [TestMethod]
    public void MapsKeysButtonsWheelAndRelativeMouseMotion()
    {
        var mapper = new CapturedInputMessageMapper();
        Assert.AreEqual("DKDN", mapper.Key((ushort)'A', true)?.Code);
        Assert.AreEqual("DKUP", mapper.Key((ushort)'A', false)?.Code);
        Assert.IsNull(mapper.Mouse(new MouseInputEvent(-10, 20, 0x0200, 0)));
        Assert.AreEqual("DMRM", mapper.Mouse(new MouseInputEvent(5, 17, 0x0200, 0))?.Code);
        Assert.AreEqual("DMDN", mapper.Mouse(new MouseInputEvent(0, 0, 0x0201, 0))?.Code);
        Assert.AreEqual("DMWM", mapper.Mouse(new MouseInputEvent(0, 0, 0x020A, 120 << 16))?.Code);
    }
}
