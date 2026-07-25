using InputLeap.Core;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class InputLeapSettingsTests
{
    [TestMethod]
    public void SettingsRoundTrip()
    {
        var directory = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new InputLeapSettingsStore(Path.Combine(directory, "settings.json"));
            var settings = new InputLeapSettings(InputLeapRole.Client, "mac.local", 24801, false, true, "zh-Hans"); store.Save(settings);
            Assert.AreEqual(settings, store.Load());
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [TestMethod]
    public void InsecureControlCannotEnableFileTransfer()
    {
        Assert.Throws<InvalidDataException>(() => new InputLeapSettings(FileTransferEnabled: true, UseTls: false).Validate());
        Assert.IsFalse(new InputLeapSettings(FileTransferEnabled: false, UseTls: false).Validate().UseTls);
    }
}
