using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class WindowsInputCaptureTests
{
    [TestMethod]
    public void InjectedKeyboardFlagsAreExcludedFromCapture()
    {
        Assert.IsFalse(WindowsInputCapture.IsInjected(0));
        Assert.IsTrue(WindowsInputCapture.IsInjected(0x10));
        Assert.IsTrue(WindowsInputCapture.IsInjected(0x11));
    }
}
