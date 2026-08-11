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

    [TestMethod]
    public async Task ClientRetriesWhenServerStartsAfterInitialFailure()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); probe.Start(); var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        var server = new ControlServer(); var client = new ControlClient("reconnect-test");
        await client.ConnectAsync("127.0.0.1", port); Assert.AreEqual(SessionState.Connecting, client.State);
        await server.StartAsync(port); await WaitForAsync(() => client.State == SessionState.Ready && server.State == SessionState.Ready, 100);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task NewConnectReplacesPendingReconnect()
    {
        static int FreePort() { var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); probe.Start(); var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop(); return port; }
        var client = new ControlClient("reconnect-test"); await client.ConnectAsync("127.0.0.1", FreePort());
        var port = FreePort(); await client.ConnectAsync("127.0.0.1", port); var server = new ControlServer(); await server.StartAsync(port);
        await WaitForAsync(() => client.State == SessionState.Ready && server.State == SessionState.Ready, 100);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    private static async Task WaitForAsync(Func<bool> ready, int attempts = 50)
    {
        for (var i = 0; i < attempts && !ready(); i++) await Task.Delay(50);
        Assert.IsTrue(ready());
    }
}
