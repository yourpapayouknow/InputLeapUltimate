using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class CoreLogicTests
{
    [TestMethod]
    public void LayoutUsesCaseInsensitiveFiveByThreeNeighbors()
    {
        var layout = new ServerScreenLayout("server", [[null, null, "up", null, null], [null, "left", "server", "right", null], [null, null, "down", null, null]]);
        Assert.AreEqual("left", layout.Neighbor("SERVER", ScreenDirection.Left));
        Assert.AreEqual("right", layout.Neighbor("server", ScreenDirection.Right));
        Assert.AreEqual("up", layout.Neighbor("server", ScreenDirection.Up));
        Assert.AreEqual("down", layout.Neighbor("server", ScreenDirection.Down));
        Assert.IsNull(layout.Neighbor("left", ScreenDirection.Left));
    }

    [TestMethod]
    public void OptionsRejectOddWireValuesAndExposeLimits()
    {
        Assert.Throws<ArgumentException>(() => new ClientOptions([ClientOptions.Heartbeat]));
        var options = new ClientOptions([ClientOptions.Heartbeat, 3000, ClientOptions.ClipboardSharing, 1, ClientOptions.ClipboardSharingSize, 1_048_576]);
        Assert.AreEqual(TimeSpan.FromSeconds(3), options.HeartbeatRate);
        Assert.IsTrue(options.ClipboardSharingEnabled);
        Assert.AreEqual(1_048_576, options.MaximumClipboardSize);
    }

    [TestMethod]
    public void ServerReportsWhenInputIsRoutedToARemoteScreen()
    {
        var server = new ControlServer();
        server.ConfigureInputRouting(new ServerScreenLayout("server", [["server", "client"]]));
        Assert.IsFalse(server.IsInputRemote);
        Assert.IsTrue(server.SwitchActiveScreen(ScreenDirection.Right));
        Assert.IsTrue(server.IsInputRemote);
        server.ReturnInputToLocal();
        Assert.IsFalse(server.IsInputRemote);
    }

    [TestMethod]
    public async Task ServerStopReturnsInputToLocal()
    {
        var server = new ControlServer(); server.ConfigureInputRouting(new ServerScreenLayout("server", [["server", "client"]]));
        await server.StartAsync(0); Assert.IsTrue(server.SwitchActiveScreen(ScreenDirection.Right));
        await server.StopAsync(); Assert.IsFalse(server.IsInputRemote);
    }

    [TestMethod]
    public void SettingsBuildsCrossScreenLayoutAndRejectsDuplicateNames()
    {
        var settings = new InputLeapSettings(LocalScreenName: "Windows", LeftScreenName: "Mac", UpScreenName: "Linux");
        var layout = settings.CreateServerScreenLayout("ignored");
        Assert.AreEqual("Mac", layout.Neighbor("windows", ScreenDirection.Left));
        Assert.AreEqual("Linux", layout.Neighbor("windows", ScreenDirection.Up));
        Assert.Throws<InvalidDataException>(() => new InputLeapSettings(LocalScreenName: "Windows", RightScreenName: "windows").CreateServerScreenLayout("ignored"));
    }

    [TestMethod]
    public void ControlWireRejectsTrailingBytes()
    {
        Assert.Throws<ProtocolException>(() => ControlWire.ReadHello(new InputLeap.Protocol.Message("Barrier", [0, 1, 0, 7, 0, 0, 0, 0, 1])));
        Assert.Throws<ProtocolException>(() => ControlWire.ReadInfo(new InputLeap.Protocol.Message("DINF", [0, 0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0, 1])));
        Assert.Throws<ProtocolException>(() => ControlWire.ReadOptions(new InputLeap.Protocol.Message("DSOP", [0, 0, 0, 0, 1])));
    }
}
