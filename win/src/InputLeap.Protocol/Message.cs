using System.Text;

namespace InputLeap.Protocol;

public sealed record Message(string Code, byte[] Body)
{
    private static readonly HashSet<string> KnownCodes = ["CNOP", "CBYE", "CINN", "COUT", "CCLP", "CSEC", "CROP", "CIAK", "QINF", "DKDN", "DKRP", "DKUP", "DMDN", "DMUP", "DMMV", "DMRM", "DMWM", "DCLP", "DINF", "DSOP", "DFTR", "DDRG", "DFCB", "EICV", "EBSY", "EUNK", "EBAD", "CALV"];
    public const string HandshakeCode = "Barrier";

    public static Message Decode(byte[] payload)
    {
        if (payload.Length >= 7 && Encoding.ASCII.GetString(payload, 0, 7) == HandshakeCode) return new(HandshakeCode, payload[7..]);
        if (payload.Length < 4) throw new ProtocolException(ProtocolErrorCode.EndOfStream);
        var code = Encoding.ASCII.GetString(payload, 0, 4);
        if (code.Any(c => c < 0x20 || c > 0x7e)) throw new ProtocolException(ProtocolErrorCode.FormatMismatch);
        if (!KnownCodes.Contains(code)) throw new ProtocolException(ProtocolErrorCode.UnknownMessageCode);
        return new(code, payload[4..]);
    }

    public byte[] EncodePayload() => Encoding.ASCII.GetBytes(Code).Concat(Body).ToArray();
    public byte[] EncodeFramed() { var writer = new ProtocolWriter(); writer.WriteBytes(EncodePayload()); return writer.FramePayload(); }
}
