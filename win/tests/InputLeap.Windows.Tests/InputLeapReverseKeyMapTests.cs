using InputLeap.Windows;
using InputLeap.Protocol;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class InputLeapReverseKeyMapTests
{
    [TestMethod]
    public void MapsWindowsVirtualKeysToInputLeapIds()
    {
        Assert.IsTrue(InputLeapKeyMap.TryFromVirtualKey(0x41, out var a)); Assert.AreEqual((ushort)0x0061, a);
        Assert.IsTrue(InputLeapKeyMap.TryFromVirtualKey(0x0D, out var enter)); Assert.AreEqual((ushort)0xEF0D, enter);
        Assert.IsFalse(InputLeapKeyMap.TryFromVirtualKey(0xFFFF, out _));
    }

    [TestMethod]
    public void IgnoresUnknownRemoteKeysButRejectsTrailingData()
    {
        var applier = new RemoteInputApplier(new WindowsInputInjector()); var unknown = ControlMessages.KeyDown(0xFFFF);
        Assert.IsTrue(applier.Apply(unknown));
        Assert.IsFalse(applier.Apply(unknown with { Body = [.. unknown.Body, 0] }));
    }

    [TestMethod]
    public void UsesConcreteModifierKeysForMaskReconciliation()
    {
        CollectionAssert.AreEquivalent(new ushort[] { 0xA0, 0xA2, 0xA4, 0x5B }, WindowsInputInjector.ModifierKeys(0x001E).ToArray());
    }
}
