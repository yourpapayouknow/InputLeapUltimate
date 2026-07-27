using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class WindowsInputCaptureTests
{
    [TestMethod]
    public void InjectedEventsAreExcludedFromCapture()
    {
        Assert.IsFalse(WindowsInputCapture.IsInjected(0));
        Assert.IsTrue(WindowsInputCapture.IsInjected(0x10));
        Assert.IsTrue(WindowsInputCapture.IsInjected(0x11));
        Assert.IsFalse(WindowsInputCapture.IsMouseInjected(0));
        Assert.IsTrue(WindowsInputCapture.IsMouseInjected(0x1));
    }

    [TestMethod]
    public void ModifierMaskUsesPostEventState()
    {
        Assert.AreEqual((ushort)0x0002, ServerInputCaptureSession.UpdateModifierMask(0, 0xA0, true, false));
        Assert.AreEqual((ushort)0, ServerInputCaptureSession.UpdateModifierMask(0x0002, 0xA0, false, false));
        Assert.AreEqual((ushort)0x0001, ServerInputCaptureSession.UpdateModifierMask(0, 0x14, true, false));
        Assert.AreEqual((ushort)0x0001, ServerInputCaptureSession.UpdateModifierMask(0x0001, 0x14, true, true));
    }
}
