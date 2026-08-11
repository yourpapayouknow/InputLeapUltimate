using InputLeap.Core;
using InputLeap.Protocol;
using System.Net;
using System.Net.Sockets;
using System.Buffers.Binary;
using System.Collections;
using System.Reflection;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class ControlSessionTests
{
    [TestMethod]
    public async Task LoopbackHandshakeReachesReadyOnBothSides()
    {
        var server = new ControlServer(); var client = new ControlClient("windows-test");
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port);
        await WaitForAsync(() => server.State == SessionState.Ready && client.State == SessionState.Ready);
        Assert.AreEqual(1, server.ClientCount); await client.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task LoopbackNegotiatesAtomicClipboard18()
    {
        var server = new ControlServer(); var client = new ControlClient("windows-test");
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port);
        await WaitForAsync(() => server.State == SessionState.Ready && client.State == SessionState.Ready);
        Assert.AreEqual(8, client.NegotiatedProtocolMinor); Assert.IsTrue(client.SupportsAtomicClipboard);
        Assert.IsTrue(server.TryGetClipboardPeer(out var peer)); Assert.AreEqual((ushort)8, peer.ProtocolMinor);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task LoopbackSocketsDisableNagle()
    {
        var server = new ControlServer(); var client = new ControlClient("windows-test");
        await server.StartAsync(0); await client.ConnectAsync("127.0.0.1", server.Port);
        await WaitForAsync(() => server.State == SessionState.Ready && client.State == SessionState.Ready);
        Assert.IsTrue(ClientSocket(client).NoDelay); Assert.IsTrue(ServerSocket(server).NoDelay);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task ReconnectedClientSocketDisablesNagle()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ControlClient("windows-test"); var firstAccept = listener.AcceptTcpClientAsync();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        using (var first = await firstAccept) first.Dispose();
        await WaitForAsync(() => client.State == SessionState.Connecting);
        using var reconnected = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await WaitForAsync(() => ClientSocket(client).Connected); Assert.IsTrue(ClientSocket(client).NoDelay);
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ClientNegotiatesTheServerProtocolMinor()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ControlClient("windows-test");
        var accept = listener.AcceptTcpClientAsync(); await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        using var peer = await accept; var stream = peer.GetStream(); await stream.WriteAsync(ControlWire.Hello(1, 6).EncodeFramed());
        var filter = new PacketStreamFilter(); var buffer = new byte[64]; byte[]? payload = null;
        while ((payload = filter.PopNextPacket()) is null) { var count = await stream.ReadAsync(buffer); filter.Append(buffer.AsSpan(0, count)); }
        var response = ControlWire.ReadHello(Message.Decode(payload));
        Assert.AreEqual((ushort)1, response.Major); Assert.AreEqual((ushort)6, response.Minor); Assert.AreEqual("windows-test", response.Name);
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ClientIgnoresFileClipboardBelowProtocol17()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ControlClient("windows-test"); var received = false; client.FileClipboardReceived += _ => received = true;
        var accept = listener.AcceptTcpClientAsync(); await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        using var peer = await accept; var stream = peer.GetStream();
        await stream.WriteAsync(ControlWire.Hello(1, 6).EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.SetOptions([]).EncodeFramed()); await WaitForAsync(() => client.State == SessionState.Ready);
        Assert.IsFalse(client.SupportsFileClipboard);
        await stream.WriteAsync(new Message("DFCB", [1]).EncodeFramed()); await Task.Delay(100);
        Assert.IsFalse(received); Assert.AreEqual(SessionState.Ready, client.State);
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ClientHonorsClipboardOptions()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ControlClient("windows-test"); var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); client.ClipboardReceived += _ => received.TrySetResult();
        var accept = listener.AcceptTcpClientAsync(); await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        using var peer = await accept; var stream = peer.GetStream();
        await stream.WriteAsync(ControlWire.Hello(1, 7).EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.SetOptions([ClientOptions.ClipboardSharing, 0]).EncodeFramed()); await WaitForAsync(() => client.State == SessionState.Ready);
        await stream.WriteAsync(ControlMessages.Clipboard(0, 1, 0, [1]).EncodeFramed()); await Task.Delay(100); Assert.IsFalse(received.Task.IsCompleted);
        await stream.WriteAsync(ControlWire.SetOptions([ClientOptions.ClipboardSharing, 1, ClientOptions.ClipboardSharingSize, 1]).EncodeFramed());
        await stream.WriteAsync(ControlMessages.Clipboard(0, 2, 0, [1, 2]).EncodeFramed()); await Task.Delay(100); Assert.IsFalse(received.Task.IsCompleted);
        await stream.WriteAsync(ControlMessages.Clipboard(0, 3, 0, [1]).EncodeFramed()); await received.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ClientNormalizesLegacy17ClipboardPayload()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new ControlClient("windows-test"); client.ClipboardReceived += data => received.TrySetResult(data);
        var accept = listener.AcceptTcpClientAsync(); await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port); using var peer = await accept; var stream = peer.GetStream();
        await stream.WriteAsync(ControlWire.Hello(1, 7).EncodeFramed()); _ = await ReadMessageAsync(stream); await stream.WriteAsync(ControlWire.SetOptions([]).EncodeFramed());
        await stream.WriteAsync(ControlMessages.Clipboard(0, 1, 0, ClipboardPayload.Encode(new ClipboardSnapshot("legacy"), true)).EncodeFramed());
        Assert.AreEqual("legacy", ClipboardPayload.Decode(await received.Task.WaitAsync(TimeSpan.FromSeconds(2)))?.Text);
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ServerIgnoresFileClipboardBelowProtocol17()
    {
        var server = new ControlServer(); var received = false; server.FileClipboardReceived += _ => received = true;
        await server.StartAsync(0); using var client = new TcpClient(); await client.ConnectAsync(IPAddress.Loopback, server.Port); var stream = client.GetStream();
        _ = await ReadMessageAsync(stream); await stream.WriteAsync(ControlWire.HelloBack("legacy", 1, 6).EncodeFramed());
        Assert.AreEqual("QINF", (await ReadMessageAsync(stream)).Code);
        await stream.WriteAsync(ControlWire.Info(1920, 1080).EncodeFramed()); _ = await ReadMessageAsync(stream); _ = await ReadMessageAsync(stream);
        await WaitForAsync(() => server.State == SessionState.Ready);
        Assert.IsTrue(server.TryGetClipboardPeer(out var clipboardPeer)); Assert.AreEqual("legacy", clipboardPeer.Name); Assert.IsFalse(server.TryGetFileClipboardPeer(out _));
        var cancel = new FileClipboardRequest(Guid.NewGuid(), [Guid.NewGuid()]);
        await server.BroadcastAsync(ControlMessages.FileClipboard(FileClipboardMessage.FromCancel(cancel).Encode())); await Task.Delay(100); Assert.IsFalse(stream.DataAvailable);
        await stream.WriteAsync(new Message("DFCB", [1]).EncodeFramed()); await Task.Delay(100);
        Assert.IsFalse(received); Assert.AreEqual(1, server.ClientCount);
        await server.StopAsync();
    }

    [TestMethod]
    public async Task ServerNormalizesLegacy17ClipboardPayload()
    {
        var server = new ControlServer(); var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously); server.ClipboardReceived += data => received.TrySetResult(data);
        await server.StartAsync(0); using var client = new TcpClient(); await client.ConnectAsync(IPAddress.Loopback, server.Port); var stream = client.GetStream();
        _ = await ReadMessageAsync(stream); await stream.WriteAsync(ControlWire.HelloBack("legacy", 1, 7).EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.Info(1920, 1080).EncodeFramed()); _ = await ReadMessageAsync(stream); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlMessages.Clipboard(0, 1, 0, ClipboardPayload.Encode(new ClipboardSnapshot("legacy"), true)).EncodeFramed());
        Assert.AreEqual("legacy", ClipboardPayload.Decode(await received.Task.WaitAsync(TimeSpan.FromSeconds(2)))?.Text);
        await server.StopAsync();
    }

    [TestMethod]
    public async Task ServerRoutesRequestsForAtomicFileOffersBackToSource()
    {
        var server = new ControlServer(); var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.ClipboardReceived += _ => received.TrySetResult(); await server.StartAsync(0);
        using var client = new TcpClient(); await client.ConnectAsync(IPAddress.Loopback, server.Port); var stream = client.GetStream();
        _ = await ReadMessageAsync(stream); await stream.WriteAsync(ControlWire.HelloBack("source", 1, 8).EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.Info(1920, 1080).EncodeFramed()); _ = await ReadMessageAsync(stream); _ = await ReadMessageAsync(stream);
        var item = new FileClipboardItem(Guid.NewGuid(), "file.txt", FileClipboardItemKind.File, 1); var offer = new FileClipboardOffer(Guid.NewGuid(), [item]);
        var payload = ClipboardPayload.Encode(new ClipboardSnapshot(FileOffer: offer));
        await stream.WriteAsync(ControlMessages.Clipboard(0, 1, 0, payload).EncodeFramed()); await received.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var request = new FileClipboardRequest(offer.Id, [item.Id]); Assert.IsTrue(await server.SendFileClipboardRequestToSourceAsync(request));
        Assert.IsTrue(ControlMessages.TryDecodeFileClipboard(await ReadMessageAsync(stream), out var routed));
        Assert.AreEqual(request.OfferId, routed?.Request?.OfferId); CollectionAssert.AreEqual(request.ItemIds.ToArray(), routed?.Request?.ItemIds.ToArray());
        await server.StopAsync();
    }

    [TestMethod]
    public async Task ServerDropsMalformedPeerWithoutFailingListener()
    {
        var server = new ControlServer(); await server.StartAsync(0);
        using (var malformed = new TcpClient())
        {
            await malformed.ConnectAsync(IPAddress.Loopback, server.Port); var stream = malformed.GetStream(); _ = await ReadMessageAsync(stream);
            await stream.WriteAsync(new Message("DINF", []).EncodeFramed());
            await WaitForAsync(() => server.ClientCount == 0 && server.State == SessionState.Connecting);
        }
        var client = new ControlClient("valid"); await client.ConnectAsync("127.0.0.1", server.Port);
        await WaitForAsync(() => client.State == SessionState.Ready && server.State == SessionState.Ready);
        await client.DisconnectAsync(); await server.StopAsync();
    }

    [TestMethod]
    public async Task ServerClampsClientDimensionsToOne()
    {
        var server = new ControlServer(); await server.StartAsync(0); using var client = new TcpClient(); await client.ConnectAsync(IPAddress.Loopback, server.Port); var stream = client.GetStream();
        _ = await ReadMessageAsync(stream); await stream.WriteAsync(ControlWire.HelloBack("zero", 1, 7).EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.Info(0, 0).EncodeFramed()); _ = await ReadMessageAsync(stream); _ = await ReadMessageAsync(stream);
        await WaitForAsync(() => server.TryGetClientSize("zero", out _, out _));
        Assert.IsTrue(server.TryGetClientSize("zero", out var width, out var height)); Assert.AreEqual((ushort)1, width); Assert.AreEqual((ushort)1, height);
        await server.StopAsync();
    }

    [TestMethod]
    public async Task ClientWaitsForOptionsAfterInfoAck()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ControlClient("windows-test"); var accept = listener.AcceptTcpClientAsync();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port); using var peer = await accept; var stream = peer.GetStream();
        await stream.WriteAsync(ControlWire.Hello(1, 6).EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.QueryInfo().EncodeFramed()); Assert.AreEqual("DINF", (await ReadMessageAsync(stream)).Code);
        await stream.WriteAsync(ControlWire.InfoAck().EncodeFramed()); await Task.Delay(100);
        Assert.AreEqual(SessionState.Handshaking, client.State);
        await stream.WriteAsync(ControlWire.SetOptions([]).EncodeFramed()); await WaitForAsync(() => client.State == SessionState.Ready);
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ClientStopsAfterInvalidOptionPairs()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); var client = new ControlClient("windows-test"); var accept = listener.AcceptTcpClientAsync();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port); using var peer = await accept; var stream = peer.GetStream();
        await stream.WriteAsync(ControlWire.Hello().EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.SetOptions([ClientOptions.Heartbeat]).EncodeFramed()); await WaitForAsync(() => client.State == SessionState.Failed);
        await Task.Delay(1200); Assert.AreEqual(SessionState.Failed, client.State);
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ClientReportsCurrentScreenSize()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ControlClient("windows-test", screenSize: () => (3000, 2000)); var accept = listener.AcceptTcpClientAsync();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port); using var peer = await accept; var stream = peer.GetStream();
        await stream.WriteAsync(ControlWire.Hello().EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.QueryInfo().EncodeFramed()); var info = ControlWire.ReadInfo(await ReadMessageAsync(stream));
        Assert.AreEqual((ushort)3000, info.Width); Assert.AreEqual((ushort)2000, info.Height);
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ClientAnswersKeepAliveWithKeepAliveAndNoOp()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ControlClient("windows-test"); var accept = listener.AcceptTcpClientAsync();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port); using var peer = await accept; var stream = peer.GetStream();
        await stream.WriteAsync(ControlWire.Hello(1, 6).EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.QueryInfo().EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.InfoAck().EncodeFramed());
        await stream.WriteAsync(ControlWire.SetOptions([]).EncodeFramed()); await WaitForAsync(() => client.State == SessionState.Ready);
        await stream.WriteAsync(new Message("CALV", []).EncodeFramed()); Assert.AreEqual("CALV", (await ReadMessageAsync(stream)).Code); Assert.AreEqual("CNOP", (await ReadMessageAsync(stream)).Code);
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ClientFailsClosedWhenAHeartbeatSessionFallsSilent()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ControlClient("windows-test");
        var accept = listener.AcceptTcpClientAsync(); await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port); using var peer = await accept; var stream = peer.GetStream();
        await stream.WriteAsync(ControlWire.Hello(1, 6).EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.QueryInfo().EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.SetOptions([ClientOptions.Heartbeat, 50]).EncodeFramed()); await WaitForAsync(() => client.State == SessionState.Ready);
        var reconnecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); client.StateChanged += state => { if (state == SessionState.Connecting) reconnecting.TrySetResult(); };
        await reconnecting.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.SendAsync(new Message("CNOP", [])));
        await client.DisconnectAsync(); listener.Stop();
    }

    [TestMethod]
    public async Task ClientForwardsEnterScreenMessagesToThePlatform()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ControlClient("windows-test"); var received = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously); client.InputReceived += message => received.TrySetResult(message);
        var accept = listener.AcceptTcpClientAsync(); await client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port); using var peer = await accept; var stream = peer.GetStream();
        await stream.WriteAsync(ControlWire.Hello(1, 6).EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.QueryInfo().EncodeFramed()); _ = await ReadMessageAsync(stream);
        await stream.WriteAsync(ControlWire.InfoAck().EncodeFramed());
        await stream.WriteAsync(ControlWire.SetOptions([]).EncodeFramed()); await WaitForAsync(() => client.State == SessionState.Ready);
        var writer = new ProtocolWriter(); writer.WriteUInt16(10); writer.WriteUInt16(20); writer.WriteUInt32(1); writer.WriteUInt16(2); await stream.WriteAsync(new Message("CINN", writer.Data).EncodeFramed());
        Assert.AreEqual("CINN", (await received.Task.WaitAsync(TimeSpan.FromSeconds(2))).Code);
        await client.DisconnectAsync(); listener.Stop();
    }

    private static async Task<Message> ReadMessageAsync(Stream stream)
    {
        var header = new byte[4]; await stream.ReadExactlyAsync(header); var body = new byte[checked((int)BinaryPrimitives.ReadUInt32BigEndian(header))]; await stream.ReadExactlyAsync(body); return Message.Decode(body);
    }
    private static async Task WaitForAsync(Func<bool> ready)
    {
        for (var i = 0; i < 50 && !ready(); i++) await Task.Delay(50);
        Assert.IsTrue(ready());
    }
    private static TcpClient ClientSocket(ControlClient client)
        => (TcpClient)typeof(ControlClient).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!;
    private static TcpClient ServerSocket(ControlServer server)
    {
        var clients = (IDictionary)typeof(ControlServer).GetField("_clients", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
        var peer = clients.Values.Cast<object>().Single();
        return (TcpClient)peer.GetType().GetProperty("Client")!.GetValue(peer)!;
    }
}
