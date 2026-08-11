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

    [TestMethod]
    public void FindsEdgesInNegativeCoordinateVirtualDesktops()
    {
        var bounds = new VirtualDesktopBounds(-1920, -1080, 3840, 2160);
        Assert.AreEqual(InputLeap.Core.ScreenDirection.Left, bounds.EdgeAt(-1920, 0));
        Assert.AreEqual(InputLeap.Core.ScreenDirection.Right, bounds.EdgeAt(1919, 0));
        Assert.AreEqual(InputLeap.Core.ScreenDirection.Up, bounds.EdgeAt(0, -1080));
        Assert.AreEqual(InputLeap.Core.ScreenDirection.Down, bounds.EdgeAt(0, 1079));
        Assert.IsNull(bounds.EdgeAt(0, 0));
    }

    [TestMethod]
    public void MapsDpiLogicalProtocolCoordinatesAcrossPhysicalDesktop()
    {
        var bounds = new VirtualDesktopBounds(0, 0, 3440, 1440);
        Assert.AreEqual((2752, 1152), bounds.ProtocolSize(120));
        Assert.AreEqual((0, 0), bounds.ProtocolToPhysical(0, 0, 120));
        Assert.AreEqual((3439, 1439), bounds.ProtocolToPhysical(2751, 1151, 120));
    }

    [TestMethod]
    public void PreservesNinetySixDpiCoordinatesAndNegativeOrigin()
    {
        var bounds = new VirtualDesktopBounds(-1920, -1080, 3840, 2160);
        Assert.AreEqual((3840, 2160), bounds.ProtocolSize(96));
        Assert.AreEqual((-1920, -1080), bounds.ProtocolToPhysical(0, 0, 96));
        Assert.AreEqual((1919, 1079), bounds.ProtocolToPhysical(3839, 2159, 96));
    }
}
