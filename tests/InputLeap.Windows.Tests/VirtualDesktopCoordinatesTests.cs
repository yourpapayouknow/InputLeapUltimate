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
    public void MapsEntryPointAcrossVirtualDesktopEdges()
    {
        var source = new VirtualDesktopBounds(-1920, -1080, 3840, 2160);
        Assert.AreEqual((ushort)1599, ScreenEntryPoint.Map(InputLeap.Core.ScreenDirection.Left, -1920, 0, source, 1600, 900).X);
        Assert.AreEqual((ushort)0, ScreenEntryPoint.Map(InputLeap.Core.ScreenDirection.Right, 1919, 0, source, 1600, 900).X);
        Assert.AreEqual((ushort)899, ScreenEntryPoint.Map(InputLeap.Core.ScreenDirection.Up, 0, -1080, source, 1600, 900).Y);
        Assert.AreEqual((ushort)0, ScreenEntryPoint.Map(InputLeap.Core.ScreenDirection.Down, 0, 1079, source, 1600, 900).Y);
    }
}
