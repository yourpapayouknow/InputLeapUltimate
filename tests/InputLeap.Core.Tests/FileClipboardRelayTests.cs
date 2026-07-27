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

    [TestMethod]
    public async Task ServerRoutesLocalFileRequestOnlyToOfferSource()
    {
        var server = new ControlServer(); var source = new ControlClient("source"); var other = new ControlClient("other");
        var sourceReceived = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously); var otherReceived = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously); var offered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.FileClipboardReceived += message => sourceReceived.TrySetResult(message); other.FileClipboardReceived += message => { if (ControlMessages.TryDecodeFileClipboard(message, out var file) && file?.Type == "request") otherReceived.TrySetResult(message); }; server.FileClipboardReceived += _ => offered.TrySetResult();
        var item = new FileClipboardItem(Guid.NewGuid(), "a.txt", FileClipboardItemKind.File, 1); var offer = new FileClipboardOffer(Guid.NewGuid(), [item]);
        await server.StartAsync(0); await source.ConnectAsync("127.0.0.1", server.Port); await other.ConnectAsync("127.0.0.1", server.Port); await WaitForAsync(() => source.State == SessionState.Ready && other.State == SessionState.Ready);
        await source.SendAsync(ControlMessages.FileClipboard(FileClipboardMessage.FromOffer(offer).Encode())); await offered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.IsTrue(await server.SendFileClipboardRequestToSourceAsync(new FileClipboardRequest(offer.Id, [item.Id])));
        Assert.IsTrue(ControlMessages.TryDecodeFileClipboard(await sourceReceived.Task.WaitAsync(TimeSpan.FromSeconds(3)), out var request)); Assert.AreEqual("request", request?.Type);
        await Task.Delay(100); Assert.IsFalse(otherReceived.Task.IsCompleted);
        await source.DisconnectAsync(); await other.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task ServerDoesNotRelayFileOffersBetweenClients()
    {
        var server = new ControlServer(); var source = new ControlClient("source"); var other = new ControlClient("other");
        var receivedByServer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var relayed = false;
        server.FileClipboardReceived += _ => receivedByServer.TrySetResult(); other.FileClipboardReceived += _ => relayed = true;
        var item = new FileClipboardItem(Guid.NewGuid(), "a.txt", FileClipboardItemKind.File, 1);
        await server.StartAsync(0); await source.ConnectAsync("127.0.0.1", server.Port); await other.ConnectAsync("127.0.0.1", server.Port); await WaitForAsync(() => source.State == SessionState.Ready && other.State == SessionState.Ready);
        await source.SendAsync(ControlMessages.FileClipboard(FileClipboardMessage.FromOffer(new FileClipboardOffer(Guid.NewGuid(), [item])).Encode()));
        await receivedByServer.Task.WaitAsync(TimeSpan.FromSeconds(3)); await Task.Delay(100); Assert.IsFalse(relayed);
        await source.DisconnectAsync(); await other.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task ServerReportsFilePeerDisconnect()
    {
        var server = new ControlServer(); var client = new ControlClient("source"); var disconnected = new TaskCompletionSource<ControlPeer>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.FileClipboardPeerDisconnected += peer => disconnected.TrySetResult(peer);
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port); await WaitForAsync(() => client.State == SessionState.Ready);
        await client.DisconnectAsync();
        Assert.AreEqual("source", (await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(3))).Name);
        await server.StopAsync();
    }

    private static async Task WaitForAsync(Func<bool> ready)
    {
        for (var i = 0; i < 50 && !ready(); i++) await Task.Delay(50);
        Assert.IsTrue(ready());
    }
}
