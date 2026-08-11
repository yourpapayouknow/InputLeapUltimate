using InputLeap.Core;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class QuicFileWireTests
{
    [TestMethod]
    public void DecodesSwiftJsonAndFramesOffer()
    {
        var swift = "{\"offer\":{\"manifest\":[{\"relativePath\":\"a.txt\",\"fileName\":\"a.txt\",\"fileSize\":1,\"sha256\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}]}}"u8.ToArray();
        var message = QuicFileWire.Decode(swift); Assert.AreEqual("offer", message.Type); Assert.AreEqual("a.txt", message.Manifest![0].FileName);
        Assert.AreEqual((uint)QuicFileWire.Encode(message).Length, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(QuicFileWire.Frame(message)));
        Assert.AreEqual("cancel", QuicFileWire.Decode("{\"cancel\":{}}"u8.ToArray()).Type);
    }

    [TestMethod]
    public void RejectsOutOfOrderOrOversizeChunks()
    {
        Assert.AreEqual((ulong)64, QuicFileWire.NextReceivedSize(0, 64, 0, 64));
        Assert.IsNull(QuicFileWire.NextReceivedSize(1, 64, 0, 64));
        Assert.IsNull(QuicFileWire.NextReceivedSize(0, QuicFileMessage.ChunkSize + 1, 0, ulong.MaxValue));
    }
}
