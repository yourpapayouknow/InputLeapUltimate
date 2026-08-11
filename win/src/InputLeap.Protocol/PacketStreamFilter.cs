using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace InputLeap.Protocol;

public sealed class PacketStreamFilter
{
    private readonly List<byte> _buffer = [];

    public void Append(ReadOnlySpan<byte> bytes) => _buffer.AddRange(bytes);

    public byte[]? PopNextPacket()
    {
        if (_buffer.Count < 4) return null;
        var length = BinaryPrimitives.ReadUInt32BigEndian(CollectionsMarshal.AsSpan(_buffer)[..4]);
        if (length > ProtocolConstants.MaxMessageLength) throw new ProtocolException(ProtocolErrorCode.InvalidMessageLength, length);
        var total = checked(4 + (int)length);
        if (_buffer.Count < total) return null;
        var packet = _buffer.GetRange(4, (int)length).ToArray();
        _buffer.RemoveRange(0, total);
        return packet;
    }

    public void Reset() => _buffer.Clear();
}
