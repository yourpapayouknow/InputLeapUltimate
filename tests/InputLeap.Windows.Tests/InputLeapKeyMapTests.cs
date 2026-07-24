using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class InputLeapKeyMapTests
{
    [TestMethod]
    public void MapsMacInputLeapKeyIdsToWindowsVirtualKeys()
    {
        Assert.IsTrue(InputLeapKeyMap.TryToVirtualKey(0x0061, out var a)); Assert.AreEqual((ushort)0x41, a);
        Assert.IsTrue(InputLeapKeyMap.TryToVirtualKey(0xEF0D, out var enter)); Assert.AreEqual((ushort)0x0D, enter);
        Assert.IsTrue(InputLeapKeyMap.TryToVirtualKey(0xEFE3, out var control)); Assert.AreEqual((ushort)0xA2, control);
        Assert.IsFalse(InputLeapKeyMap.TryToVirtualKey(0xFFFF, out _));
    }
}
