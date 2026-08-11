namespace InputLeap.Protocol;

/// <summary>Byte-exact InputLeap control-message constructors for input and clipboard traffic.</summary>
public static class ControlMessages
{
    public static Message KeyDown(ushort key, ushort mask = 0, ushort button = 0) => Key("DKDN", key, mask, button);
    public static Message KeyUp(ushort key, ushort mask = 0, ushort button = 0) => Key("DKUP", key, mask, button);
    public static Message KeyRepeat(ushort key, ushort mask = 0, ushort count = 1, ushort button = 0)
    {
        var writer = new ProtocolWriter(); writer.WriteUInt16(key); writer.WriteUInt16(mask); writer.WriteUInt16(count); writer.WriteUInt16(button); return new Message("DKRP", writer.Data);
    }
    public static Message Enter(ushort x, ushort y, uint sequence, ushort mask)
    {
        var writer = new ProtocolWriter(); writer.WriteUInt16(x); writer.WriteUInt16(y); writer.WriteUInt32(sequence); writer.WriteUInt16(mask); return new Message("CINN", writer.Data);
    }
    public static Message MouseDown(byte button) => new("DMDN", [button]);
    public static Message MouseUp(byte button) => new("DMUP", [button]);
    public static Message MouseMove(ushort x, ushort y)
    {
        var writer = new ProtocolWriter(); writer.WriteUInt16(x); writer.WriteUInt16(y); return new Message("DMMV", writer.Data);
    }
    public static Message MouseRelative(short x, short y) => TwoShorts("DMRM", x, y);
    public static Message MouseWheel(short x, short y) => TwoShorts("DMWM", x, y);
    public static Message Clipboard(byte id, uint sequence, byte mark, byte[] data)
    {
        var writer = new ProtocolWriter(); writer.WriteUInt8(id); writer.WriteUInt32(sequence); writer.WriteUInt8(mark); writer.WriteData(data); return new Message("DCLP", writer.Data);
    }
    public static Message FileClipboard(byte[] data)
    {
        var writer = new ProtocolWriter(); writer.WriteData(data); return new Message("DFCB", writer.Data);
    }
    public static bool TryReadClipboard(Message message, out byte[] data)
    {
        data = [];
        if (message.Code != "DCLP") return false;
        try
        {
            var reader = new ProtocolReader(message.Body); _ = reader.ReadUInt8(); _ = reader.ReadUInt32(); _ = reader.ReadUInt8(); data = reader.ReadData();
            return reader.BytesRemaining == 0;
        }
        catch (ProtocolException) { return false; }
    }
    public static bool TryReadFileClipboard(Message message, out byte[] data)
    {
        data = [];
        if (message.Code != "DFCB") return false;
        try { var reader = new ProtocolReader(message.Body); data = reader.ReadData(); return reader.BytesRemaining == 0; }
        catch (ProtocolException) { return false; }
    }
    public static bool TryDecodeFileClipboard(Message message, out FileClipboardMessage? fileClipboard)
    {
        fileClipboard = null;
        try { if (!TryReadFileClipboard(message, out var data)) return false; fileClipboard = FileClipboardMessage.Decode(data); return true; }
        catch (FileClipboardException) { return false; }
    }

    private static Message Key(string code, ushort key, ushort mask, ushort button)
    {
        var writer = new ProtocolWriter(); writer.WriteUInt16(key); writer.WriteUInt16(mask); writer.WriteUInt16(button); return new Message(code, writer.Data);
    }
    private static Message TwoShorts(string code, short x, short y)
    {
        var writer = new ProtocolWriter(); writer.WriteInt16(x); writer.WriteInt16(y); return new Message(code, writer.Data);
    }
}
