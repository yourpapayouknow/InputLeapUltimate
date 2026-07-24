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
}
