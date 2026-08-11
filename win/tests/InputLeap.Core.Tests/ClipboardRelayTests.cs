using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class ClipboardRelayTests
{
    [TestMethod]
    public async Task ServerReceivesClientClipboardFrame()
    {
        var server = new ControlServer(); var client = new ControlClient("windows-test");
        var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.ClipboardReceived += message => { received.TrySetResult(message); };
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port);
        await WaitForAsync(() => server.State == SessionState.Ready && client.State == SessionState.Ready);

        await client.SendClipboardAsync(0, 1, 0, [1, 2, 3]);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, await received.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        await client.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task MalformedClipboardFrameDropsOnlySender()
    {
        var server = new ControlServer(); var client = new ControlClient("windows-test");
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); client.StateChanged += state => { if (state == SessionState.Disconnected) disconnected.TrySetResult(); };
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port);
        await WaitForAsync(() => server.State == SessionState.Ready && client.State == SessionState.Ready);

        await client.SendAsync(new Message("DCLP", [1, 2, 3]));
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await WaitForAsync(() => server.State == SessionState.Ready && client.State == SessionState.Ready);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    private static async Task WaitForAsync(Func<bool> ready)
    {
        for (var i = 0; i < 50 && !ready(); i++) await Task.Delay(50);
        Assert.IsTrue(ready());
    }
}
