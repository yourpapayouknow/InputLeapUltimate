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

    [TestMethod]
    public void MapsFunctionAndPunctuationKeysInBothDirections()
    {
        Assert.IsTrue(InputLeapKeyMap.TryToVirtualKey(0xEFBE, out var f1)); Assert.AreEqual((ushort)0x70, f1);
        Assert.IsTrue(InputLeapKeyMap.TryToVirtualKey(0xEFC9, out var f12)); Assert.AreEqual((ushort)0x7B, f12);
        Assert.IsTrue(InputLeapKeyMap.TryToVirtualKey((ushort)';', out var semicolon)); Assert.AreEqual((ushort)0xBA, semicolon);
        Assert.IsTrue(InputLeapKeyMap.TryFromVirtualKey(0x70, out var f1Id)); Assert.AreEqual((ushort)0xEFBE, f1Id);
        Assert.IsTrue(InputLeapKeyMap.TryFromVirtualKey(0x7B, out var f12Id)); Assert.AreEqual((ushort)0xEFC9, f12Id);
        Assert.IsTrue(InputLeapKeyMap.TryFromVirtualKey(0xBA, out var semicolonId)); Assert.AreEqual((ushort)';', semicolonId);
    }
}
