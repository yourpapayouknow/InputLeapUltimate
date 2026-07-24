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
}
