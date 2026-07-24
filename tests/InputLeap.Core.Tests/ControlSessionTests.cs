using InputLeap.Core;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class ControlSessionTests
{
    [TestMethod]
    public async Task LoopbackHandshakeReachesReadyOnBothSides()
    {
        var port = Random.Shared.Next(30000, 40000); var server = new ControlServer(); var client = new ControlClient("windows-test");
        await server.StartAsync(port); await client.ConnectAsync("127.0.0.1", port);
        await WaitForAsync(() => server.State == SessionState.Ready && client.State == SessionState.Ready);
        Assert.AreEqual(1, server.ClientCount); await client.DisconnectAsync(); await server.StopAsync();
    }
    private static async Task WaitForAsync(Func<bool> ready)
    {
        for (var i = 0; i < 50 && !ready(); i++) await Task.Delay(50);
        Assert.IsTrue(ready());
    }
}
