using InputLeap.Protocol;

namespace InputLeap.Core;

public static class ControlWire
{
    public const ushort Major = 1;
    public const ushort Minor = 8;
    public const ushort FileClipboardMinor = 7;
    public const ushort AtomicClipboardMinor = 8;

    public static Message Hello(ushort major = Major, ushort minor = Minor)
    {
        var w = new ProtocolWriter(); w.WriteUInt16(major); w.WriteUInt16(minor); return new(Message.HandshakeCode, w.Data);
    }
    public static Message HelloBack(string name, ushort major = Major, ushort minor = Minor)
    {
        var w = new ProtocolWriter(); w.WriteUInt16(major); w.WriteUInt16(minor); w.WriteString(name); return new(Message.HandshakeCode, w.Data);
    }
    public static (ushort Major, ushort Minor, string? Name) ReadHello(Message message)
    {
        if (message.Code != Message.HandshakeCode) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
        var reader = new ProtocolReader(message.Body);
        var major = reader.ReadUInt16(); var minor = reader.ReadUInt16();
        var name = reader.BytesRemaining == 0 ? null : reader.ReadString();
        if (reader.BytesRemaining != 0) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
        return (major, minor, name);
    }
    public static Message QueryInfo() => new("QINF", []);
    public static Message Info(ushort width, ushort height)
    {
        var w = new ProtocolWriter(); foreach (var value in new ushort[] { 0, 0, width, height, 0, (ushort)(width / 2), (ushort)(height / 2) }) w.WriteUInt16(value); return new("DINF", w.Data);
    }
    public static (ushort Width, ushort Height) ReadInfo(Message message)
    {
        if (message.Code != "DINF") throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
        var r = new ProtocolReader(message.Body); _ = r.ReadUInt16(); _ = r.ReadUInt16(); var width = r.ReadUInt16(); var height = r.ReadUInt16(); _ = r.ReadUInt16(); _ = r.ReadUInt16(); _ = r.ReadUInt16(); if (r.BytesRemaining != 0) throw new ProtocolException(ProtocolErrorCode.FormatMismatch); return (width, height);
    }
    public static Message InfoAck() => new("CIAK", []);
    public static Message SetOptions(IReadOnlyList<uint> values)
    {
        var w = new ProtocolWriter(); w.WriteUInt32((uint)values.Count); foreach (var value in values) w.WriteUInt32(value); return new("DSOP", w.Data);
    }
    public static IReadOnlyList<uint> ReadOptions(Message message)
    {
        if (message.Code != "DSOP") throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
        var r = new ProtocolReader(message.Body); var count = r.ReadUInt32(); if (count > ProtocolConstants.MaxListLength / 4) throw new ProtocolException(ProtocolErrorCode.ListTooLong, count);
        var values = new uint[count]; for (var i = 0; i < values.Length; i++) values[i] = r.ReadUInt32(); if (r.BytesRemaining != 0) throw new ProtocolException(ProtocolErrorCode.FormatMismatch); return values;
    }
}
