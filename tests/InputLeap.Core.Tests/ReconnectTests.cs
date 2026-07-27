using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class ReconnectTests
{
    [TestMethod]
    public async Task ClientReconnectsAfterServerReturns()
    {
        var server = new ControlServer(); var client = new ControlClient("reconnect-test");
        await server.StartAsync(0); var port = server.Port; await client.ConnectAsync("127.0.0.1", port); await WaitForAsync(() => client.State == SessionState.Ready);
        await server.StopAsync(); await WaitForAsync(() => client.State == SessionState.Connecting); Assert.IsFalse(client.SupportsFileClipboard);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.SendAsync(new Message("CNOP", [])));
        await server.StartAsync(port); await WaitForAsync(() => client.State == SessionState.Ready && server.State == SessionState.Ready, 100);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    private static async Task WaitForAsync(Func<bool> ready, int attempts = 50)
    {
        for (var i = 0; i < attempts && !ready(); i++) await Task.Delay(50);
        Assert.IsTrue(ready());
    }
}
