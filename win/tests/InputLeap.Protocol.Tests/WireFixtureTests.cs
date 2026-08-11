using InputLeap.Protocol;
using System.Text;

namespace InputLeap.Protocol.Tests;

[TestClass]
public sealed class WireFixtureTests
{
    [TestMethod]
    public void SwiftFixturesRoundTripByteForByte()
    {
        var filter = new PacketStreamFilter();
        foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "control-wire.txt")))
        {
            var parts = line.Split('=', 2);
            var expected = Convert.FromHexString(parts[1].Replace(" ", ""));
            filter.Append(expected);
            var payload = filter.PopNextPacket();
            Assert.IsNotNull(payload, parts[0]);
            CollectionAssert.AreEqual(expected, Message.Decode(payload).EncodeFramed(), parts[0]);
        }
    }

    [TestMethod]
    public void FragmentedFramesAndOversizedLengthAreHandled()
    {
        var filter = new PacketStreamFilter();
        filter.Append([0, 0, 0]);
        Assert.IsNull(filter.PopNextPacket());
        filter.Append([4, (byte)'C', (byte)'N', (byte)'O', (byte)'P']);
        CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("CNOP"), filter.PopNextPacket());
        filter.Append([0xff, 0xff, 0xff, 0xff]);
        try
        {
            filter.PopNextPacket();
            Assert.Fail("Expected an oversized frame to fail.");
        }
        catch (ProtocolException error)
        {
            Assert.AreEqual(ProtocolErrorCode.InvalidMessageLength, error.Code);
        }
    }
}
