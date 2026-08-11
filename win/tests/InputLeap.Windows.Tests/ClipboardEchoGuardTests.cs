using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class ClipboardEchoGuardTests
{
    [TestMethod]
    public void RemoteClipboardChangeIsSuppressedOnlyOnce()
    {
        var guard = new ClipboardEchoGuard();
        guard.MarkRemote("同步内容");

        Assert.IsFalse(guard.ShouldPublish("同步内容"));
        Assert.IsTrue(guard.ShouldPublish("同步内容"));
    }

    [TestMethod]
    public void DifferentLocalClipboardChangeIsPublished()
    {
        var guard = new ClipboardEchoGuard();
        guard.MarkRemote("远端");

        Assert.IsTrue(guard.ShouldPublish("本地"));
        Assert.IsFalse(guard.ShouldPublish("远端"));
    }
}
