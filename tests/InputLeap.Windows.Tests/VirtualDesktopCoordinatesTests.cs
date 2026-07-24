using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class VirtualDesktopCoordinatesTests
{
    [TestMethod]
    public void AbsoluteCoordinatesClampAcrossNegativeVirtualDesktop()
    {
        Assert.AreEqual(0, VirtualDesktopCoordinates.ToAbsolute(-1920, -1920, 3840));
        Assert.AreEqual(65535, VirtualDesktopCoordinates.ToAbsolute(1919, -1920, 3840));
        Assert.AreEqual(0, VirtualDesktopCoordinates.ToAbsolute(-9999, -1920, 3840));
        Assert.AreEqual(65535, VirtualDesktopCoordinates.ToAbsolute(9999, -1920, 3840));
    }
}
