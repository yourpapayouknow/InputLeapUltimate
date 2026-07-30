using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class NativeClipboardListenerTests
{
    [TestMethod]
    public void SuppressedRemoteChangeDoesNotReadDelayedFiles()
    {
        using var listener = new NativeClipboardListener(0);
        var reads = 0;

        listener.SuppressNextFileChange();
        var suppressed = listener.ReadChangedFiles(() => { reads++; return ["remote.txt"]; });
        var local = listener.ReadChangedFiles(() => { reads++; return ["local.txt"]; });

        Assert.IsNull(suppressed);
        CollectionAssert.AreEqual(new[] { "local.txt" }, local?.ToArray());
        Assert.AreEqual(1, reads);
    }
}
