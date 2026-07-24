using System.Text;

namespace InputLeap.Protocol;

public sealed record Message(string Code, byte[] Body)
{
    public const string HandshakeCode = "Barrier";

    public static Message Decode(byte[] payload)
    {
        if (payload.Length >= 7 && Encoding.ASCII.GetString(payload, 0, 7) == HandshakeCode)
            return new(HandshakeCode, payload[7..]);
        if (payload.Length < 4) throw new ProtocolException(ProtocolErrorCode.EndOfStream);
        var code = Encoding.ASCII.GetString(payload, 0, 4);
        if (code.Any(c => c < 0x20 || c > 0x7e)) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
        return new(code, payload[4..]);
    }

    public byte[] EncodePayload() => Encoding.ASCII.GetBytes(Code).Concat(Body).ToArray();

    public byte[] EncodeFramed()
    {
        var writer = new ProtocolWriter();
        writer.WriteBytes(EncodePayload());
        return writer.FramePayload();
    }
}
