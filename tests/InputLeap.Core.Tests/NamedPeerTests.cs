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

    private static async Task WaitForAsync(Func<bool> ready)
    {
        for (var i = 0; i < 60 && !ready(); i++) await Task.Delay(50);
        Assert.IsTrue(ready());
    }
}
