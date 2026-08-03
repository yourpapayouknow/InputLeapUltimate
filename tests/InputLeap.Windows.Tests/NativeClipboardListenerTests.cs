using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class NativeClipboardListenerTests
{
    [TestMethod]
    public void SuppressedRemoteSequenceDoesNotReadDelayedFiles()
    {
        using var listener = new NativeClipboardListener(0);
        var reads = 0;

        listener.SuppressNextFileChange();
        var suppressed = listener.ReadChangedFiles(() => { reads++; return ["remote.txt"]; }, 41);
        var duplicate = listener.ReadChangedFiles(() => { reads++; return ["duplicate.txt"]; }, 41);
        var local = listener.ReadChangedFiles(() => { reads++; return ["local.txt"]; }, 42);

        Assert.IsNull(suppressed);
        Assert.IsNull(duplicate);
        CollectionAssert.AreEqual(new[] { "local.txt" }, local?.ToArray());
        Assert.AreEqual(1, reads);
    }
}
