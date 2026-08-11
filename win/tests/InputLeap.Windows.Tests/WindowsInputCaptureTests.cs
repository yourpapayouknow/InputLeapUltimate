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

    [TestMethod]
    public void MotionLifecycleSeparatesDirectionsAndFiltersWarpStaleAndBogusMotion()
    {
        var lifecycle = new WindowsMouseMotionLifecycle();
        var bounds = new VirtualDesktopBounds(-1920, 0, 3840, 1080);
        lifecycle.SaveMousePosition(100, 100);
        var primary = lifecycle.Move(105, 103, bounds, 960, 540);
        Assert.AreEqual(WindowsMouseMotionKind.Primary, primary.Kind);
        Assert.AreEqual(105, primary.X); Assert.AreEqual(103, primary.Y);

        var mark = lifecycle.NextMark(); lifecycle.Leave(960, 540);
        Assert.AreEqual(WindowsMouseMotionKind.Ignored, lifecycle.Move(963, 542, bounds, 960, 540).Kind);
        lifecycle.ReceiveMark(mark);
        lifecycle.PreWarp(960, 540);
        Assert.AreEqual(WindowsMouseMotionKind.Ignored, lifecycle.Move(1920, 540, bounds, 960, 540).Kind);
        lifecycle.PostWarp();

        var first = lifecycle.Move(963, 542, bounds, 960, 540);
        Assert.AreEqual(WindowsMouseMotionKind.Secondary, first.Kind); Assert.AreEqual(3, first.X); Assert.AreEqual(2, first.Y);
        lifecycle.PreWarp(960, 540); lifecycle.PostWarp();
        var second = lifecycle.Move(964, 541, bounds, 960, 540);
        Assert.AreEqual(WindowsMouseMotionKind.Secondary, second.Kind); Assert.AreEqual(4, second.X); Assert.AreEqual(1, second.Y);
        lifecycle.PreWarp(960, 540); lifecycle.PostWarp();
        Assert.AreEqual(WindowsMouseMotionKind.BogusSecondary, lifecycle.Move(1915, 540, bounds, 960, 540).Kind);

        Assert.IsFalse(ServerInputCaptureSession.AcceptsMotion(true, false, mark, mark));
        Assert.IsFalse(ServerInputCaptureSession.AcceptsMotion(false, true, mark, mark));
        Assert.IsFalse(ServerInputCaptureSession.AcceptsMotion(true, true, mark - 1, mark));
        Assert.IsTrue(ServerInputCaptureSession.AcceptsMotion(true, true, mark, mark));
        Assert.IsTrue(ServerInputCaptureSession.ShouldPassLocalKeyRelease(true, false, true));
        Assert.IsFalse(ServerInputCaptureSession.ShouldPassLocalKeyRelease(true, true, true));
    }
}
