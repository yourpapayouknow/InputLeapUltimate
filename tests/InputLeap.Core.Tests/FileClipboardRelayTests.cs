using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class FileClipboardRelayTests
{
    [TestMethod]
    public async Task ServerReceivesValidFileClipboardOffer()
    {
        var server = new ControlServer(); var client = new ControlClient("windows-test"); var result = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously); var sender = new TaskCompletionSource<ControlPeer>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.FileClipboardReceived += message => { result.TrySetResult(message); };
        server.FileClipboardReceivedFrom += (peer, _) => { sender.TrySetResult(peer); };
        var item = new FileClipboardItem(Guid.NewGuid(), "a.txt", FileClipboardItemKind.File, 1);
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port); await WaitForAsync(() => client.State == SessionState.Ready);
        await client.SendAsync(ControlMessages.FileClipboard(FileClipboardMessage.FromOffer(new FileClipboardOffer(Guid.NewGuid(), [item])).Encode()));
        Assert.AreEqual("DFCB", (await result.Task.WaitAsync(TimeSpan.FromSeconds(3))).Code);
        Assert.AreEqual("windows-test", (await sender.Task.WaitAsync(TimeSpan.FromSeconds(3))).Name);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    private static async Task WaitForAsync(Func<bool> ready)
    {
        for (var i = 0; i < 50 && !ready(); i++) await Task.Delay(50);
        Assert.IsTrue(ready());
    }
}
