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
            var settings = new InputLeapSettings(InputLeapRole.Client, "mac.local", 24801, false, true, "zh-Hans", AutoStart: true); store.Save(settings);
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

    [TestMethod]
    public void ExportsTheInputLeapScreenGrid()
    {
        var settings = new InputLeapSettings(LocalScreenName: "windows", LeftScreenName: "mac-left", RightScreenName: "mac-right", UpScreenName: "mac-up");
        var text = settings.ToServerConfiguration("ignored");
        StringAssert.Contains(text, "section: screens\n\tmac-up:\n\tmac-left:\n\twindows:\n\tmac-right:\nend");
        StringAssert.Contains(text, "\twindows:\n\t\tleft = mac-left\n\t\tright = mac-right\n\t\tup = mac-up\n");
    }

    [TestMethod]
    public void PersistsConfiguredFileTransferDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new InputLeapSettingsStore(Path.Combine(directory, "settings.json")); var transfer = Path.Combine(directory, "transfers");
            store.Save(new InputLeapSettings(FileTransferDirectory: transfer)); Assert.AreEqual(transfer, store.Load().FileTransferDirectory);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [TestMethod]
    public void UsesThePersistedFiveColumnScreenGrid()
    {
        var grid = new string?[][] { [null, null, null, null, null], [null, "left", "server", "right", null], [null, null, null, null, null] };
        var settings = new InputLeapSettings(LocalScreenName: "server", ServerScreenGrid: grid);
        Assert.AreEqual("left", settings.CreateServerScreenLayout("ignored").Neighbor("server", ScreenDirection.Left));
        Assert.AreEqual("right", settings.CreateServerScreenLayout("ignored").Neighbor("server", ScreenDirection.Right));
    }
}
