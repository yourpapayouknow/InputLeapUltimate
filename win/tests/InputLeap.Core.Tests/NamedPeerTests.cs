using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class NamedPeerTests
{
    [TestMethod]
    public async Task ServerRoutesInputToNamedClientOnly()
    {
        var server = new ControlServer(); var left = new ControlClient("left"); var right = new ControlClient("right");
        var received = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously); right.InputReceived += message => { received.TrySetResult(message); };
        await server.StartAsync(0); await left.ConnectAsync("127.0.0.1", server.Port); await right.ConnectAsync("127.0.0.1", server.Port);
        await WaitForAsync(() => server.ClientNames.Count == 2 && left.State == SessionState.Ready && right.State == SessionState.Ready);
        Assert.IsTrue(await server.SendToClientAsync("right", ControlMessages.KeyDown((ushort)'a')));
        Assert.AreEqual("DKDN", (await received.Task.WaitAsync(TimeSpan.FromSeconds(3))).Code);
        Assert.IsFalse(await server.SendToClientAsync("missing", ControlMessages.KeyDown((ushort)'a')));
        await left.DisconnectAsync(); await right.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task ActiveScreenRoutesOnlyAfterLeavingLocal()
    {
        var server = new ControlServer(); var client = new ControlClient("right"); var received = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.InputReceived += message => { received.TrySetResult(message); };
        server.ConfigureInputRouting(new ServerScreenLayout("server", [["server", "right"]]));
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port); await WaitForAsync(() => client.State == SessionState.Ready);
        Assert.IsFalse(await server.SendToActiveClientAsync(ControlMessages.KeyDown((ushort)'a')));
        Assert.IsTrue(server.SwitchActiveScreen(ScreenDirection.Right)); Assert.IsTrue(await server.SendToActiveClientAsync(ControlMessages.KeyDown((ushort)'a')));
        Assert.IsTrue(server.TryGetActivePeer(out var peer)); Assert.AreEqual("right", peer.Name); Assert.AreEqual("127.0.0.1", peer.Host);
        Assert.AreEqual("DKDN", (await received.Task.WaitAsync(TimeSpan.FromSeconds(3))).Code);
        server.ReturnInputToLocal(); Assert.IsFalse(await server.SendToActiveClientAsync(ControlMessages.KeyDown((ushort)'a')));
        await client.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task ActiveScreenReturnsLocalWhenClientDisconnects()
    {
        var server = new ControlServer(); var client = new ControlClient("right");
        server.ConfigureInputRouting(new ServerScreenLayout("server", [["server", "right"]]));
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port); await WaitForAsync(() => client.State == SessionState.Ready);
        Assert.IsTrue(server.SwitchActiveScreen(ScreenDirection.Right)); Assert.IsTrue(server.IsInputRemote);
        await client.DisconnectAsync(); await WaitForAsync(() => !server.IsInputRemote);
        await server.StopAsync();
    }

    [TestMethod]
    public async Task ServerSelectsActiveFileClipboardPeer()
    {
        var server = new ControlServer(); var left = new ControlClient("left"); var right = new ControlClient("right");
        server.ConfigureInputRouting(new ServerScreenLayout("server", [["left", "server", "right"]]));
        await server.StartAsync(0); await left.ConnectAsync("127.0.0.1", server.Port); await right.ConnectAsync("127.0.0.1", server.Port);
        await WaitForAsync(() => left.State == SessionState.Ready && right.State == SessionState.Ready);
        Assert.IsFalse(server.TryGetFileClipboardPeer(out _));
        Assert.IsTrue(server.SwitchActiveScreen(ScreenDirection.Right)); Assert.IsTrue(server.TryGetFileClipboardPeer(out var peer)); Assert.AreEqual("right", peer.Name);
        await left.DisconnectAsync(); await right.DisconnectAsync(); await server.StopAsync();
    }

    private static async Task WaitForAsync(Func<bool> ready)
    {
        for (var i = 0; i < 60 && !ready(); i++) await Task.Delay(50);
        Assert.IsTrue(ready());
    }
}
