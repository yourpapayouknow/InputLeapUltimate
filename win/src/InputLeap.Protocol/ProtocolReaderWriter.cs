using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace InputLeap.Protocol;

public static class ProtocolConstants
{
    public const uint MaxMessageLength = 4 * 1024 * 1024;
    public const uint MaxStringLength = 1 * 1024 * 1024;
    public const uint MaxListLength = 1 * 1024 * 1024;
}

public sealed class ProtocolReader(byte[] data)
{
    private int _offset;

    public int BytesRemaining => data.Length - _offset;

    public byte ReadUInt8() => ReadBytes(1)[0];
    public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(2));
    public short ReadInt16() => BinaryPrimitives.ReadInt16BigEndian(ReadBytes(2));
    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32BigEndian(ReadBytes(4));

    public string ReadString()
    {
        var length = ReadUInt32();
        if (length > ProtocolConstants.MaxStringLength) throw new ProtocolException(ProtocolErrorCode.StringTooLong, length);
        try { return new UTF8Encoding(false, true).GetString(ReadBytes(checked((int)length))); }
        catch (DecoderFallbackException) { throw new ProtocolException(ProtocolErrorCode.FormatMismatch); }
    }

    public byte[] ReadData()
    {
        var length = ReadUInt32();
        if (length > ProtocolConstants.MaxListLength) throw new ProtocolException(ProtocolErrorCode.ListTooLong, length);
        return ReadBytes(checked((int)length));
    }

    public byte[] ReadBytes(int count)
    {
        if (count < 0 || count > BytesRemaining) throw new ProtocolException(ProtocolErrorCode.EndOfStream);
        var result = data[_offset..(_offset + count)];
        _offset += count;
        return result;
    }
}

public sealed class ProtocolWriter
{
    private readonly List<byte> _data = [];
    public byte[] Data => [.. _data];

    public void WriteUInt8(byte value) => _data.Add(value);
    public void WriteUInt16(ushort value) => WriteBytes([(byte)(value >> 8), (byte)value]);
    public void WriteInt16(short value) => WriteUInt16(unchecked((ushort)value));
    public void WriteUInt32(uint value) => WriteBytes([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);
    public void WriteString(string value) { var bytes = Encoding.UTF8.GetBytes(value); WriteUInt32(checked((uint)bytes.Length)); WriteBytes(bytes); }
    public void WriteData(byte[] value) { WriteUInt32(checked((uint)value.Length)); WriteBytes(value); }
    public void WriteBytes(ReadOnlySpan<byte> bytes) => _data.AddRange(bytes);
    public byte[] FramePayload() { var writer = new ProtocolWriter(); writer.WriteUInt32(checked((uint)_data.Count)); writer.WriteBytes(CollectionsMarshal.AsSpan(_data)); return writer.Data; }
}
