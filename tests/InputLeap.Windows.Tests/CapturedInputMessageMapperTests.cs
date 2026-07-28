using InputLeap.Windows;
using InputLeap.Protocol;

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
        var right = new ProtocolReader(mapper.Mouse(new MouseInputEvent(0, 0, 0x0204, 0))!.Body); Assert.AreEqual((byte)2, right.ReadUInt8());
        var middle = new ProtocolReader(mapper.Mouse(new MouseInputEvent(0, 0, 0x0207, 0))!.Body); Assert.AreEqual((byte)3, middle.ReadUInt8());
        Assert.AreEqual("DMWM", mapper.Mouse(new MouseInputEvent(0, 0, 0x020A, 120 << 16))?.Code);
        var horizontal = mapper.Mouse(new MouseInputEvent(0, 0, 0x020E, 120 << 16))!; var wheel = new ProtocolReader(horizontal.Body);
        Assert.AreEqual((short)120, wheel.ReadInt16()); Assert.AreEqual((short)0, wheel.ReadInt16());
        mapper.ResetMouse(50, 50); _ = mapper.Mouse(new MouseInputEvent(55, 47, 0x0200, 0));
        Assert.AreEqual((short)5, mapper.LastDeltaX); Assert.AreEqual((short)-3, mapper.LastDeltaY);
    }

    [TestMethod]
    public void IncludesModifierMaskInKeyboardFrames()
    {
        var message = new CapturedInputMessageMapper().Key((ushort)'A', true, 0x0006)!; var reader = new ProtocolReader(message.Body);
        Assert.AreEqual((ushort)'a', reader.ReadUInt16()); Assert.AreEqual((ushort)0x0006, reader.ReadUInt16()); Assert.AreEqual((ushort)0, reader.ReadUInt16());
        var repeat = new CapturedInputMessageMapper().Key((ushort)'A', true, 0x0006, repeat: true)!; var repeatReader = new ProtocolReader(repeat.Body);
        Assert.AreEqual("DKRP", repeat.Code); Assert.AreEqual((ushort)'a', repeatReader.ReadUInt16()); Assert.AreEqual((ushort)0x0006, repeatReader.ReadUInt16()); Assert.AreEqual((ushort)1, repeatReader.ReadUInt16());
    }

    [TestMethod]
    public void PreservesSignedHighResolutionWheelDeltasOnBothAxes()
    {
        var mapper = new CapturedInputMessageMapper();
        var vertical = new ProtocolReader(mapper.Mouse(new MouseInputEvent(0, 0, 0x020A, unchecked(-30 << 16)))!.Body);
        Assert.AreEqual((short)0, vertical.ReadInt16());
        Assert.AreEqual((short)-30, vertical.ReadInt16());
        var horizontal = new ProtocolReader(mapper.Mouse(new MouseInputEvent(0, 0, 0x020E, 15 << 16))!.Body);
        Assert.AreEqual((short)15, horizontal.ReadInt16());
        Assert.AreEqual((short)0, horizontal.ReadInt16());
    }
}
