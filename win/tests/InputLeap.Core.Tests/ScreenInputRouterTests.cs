using InputLeap.Core;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class ScreenInputRouterTests
{
    [TestMethod]
    public void FollowsConfiguredNeighborsAndReturnsToLocal()
    {
        var router = new ScreenInputRouter(new ServerScreenLayout("server", [["mac", "server", "windows"]]));
        Assert.IsTrue(router.Switch(ScreenDirection.Left)); Assert.AreEqual("mac", router.ActiveScreenName);
        Assert.IsFalse(router.Switch(ScreenDirection.Left));
        router.ReturnToLocal(); Assert.IsTrue(router.IsLocal);
        Assert.IsTrue(router.Switch(ScreenDirection.Right)); Assert.AreEqual("windows", router.ActiveScreenName);
    }

    [TestMethod]
    public void RoutesPointerAcrossRemoteScreensAndBackToLocal()
    {
        var router = new ScreenInputRouter(new ServerScreenLayout("server", [["server", "right", "far"]]));
        (int Width, int Height)? Size(string name) => name switch { "right" => (100, 50), "far" => (200, 100), _ => null };
        var entered = router.EnterRemote(ScreenDirection.Right, 1919, 540, 0, 0, 1920, 1080, Size);
        Assert.AreEqual("right", entered?.ScreenName); Assert.AreEqual(0, entered?.X); Assert.IsTrue(entered?.Enter);
        var far = router.MoveRemote(100, 0, 0, 0, 1920, 1080, Size);
        Assert.AreEqual("right", far?.LeaveScreen); Assert.AreEqual("far", far?.ScreenName); Assert.AreEqual(0, far?.X);
        _ = router.MoveRemote(-1, 0, 0, 0, 1920, 1080, Size);
        var local = router.MoveRemote(-100, 0, 0, 0, 1920, 1080, Size);
        Assert.IsTrue(local?.ReturnedLocal); Assert.AreEqual(1918, local?.X); Assert.IsTrue(router.IsLocal);
    }

    [TestMethod]
    public void ClampsPointerWhenRemoteNeighborIsUnavailable()
    {
        var router = new ScreenInputRouter(new ServerScreenLayout("server", [["server", "right", "offline"]]));
        (int Width, int Height)? Size(string name) => name == "right" ? (100, 50) : null;
        _ = router.EnterRemote(ScreenDirection.Right, 99, 25, 0, 0, 100, 50, Size);
        var route = router.MoveRemote(100, 0, 0, 0, 100, 50, Size);
        Assert.AreEqual("right", route?.ScreenName); Assert.AreEqual(99, route?.X); Assert.IsFalse(route?.Enter);
    }
}
