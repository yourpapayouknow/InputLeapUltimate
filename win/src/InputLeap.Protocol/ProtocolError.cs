namespace InputLeap.Protocol;

public enum ProtocolErrorCode
{
    InvalidMessageLength,
    EndOfStream,
    FormatMismatch,
    StringTooLong,
    ListTooLong,
    UnknownMessageCode,
}

public sealed class ProtocolException(ProtocolErrorCode code, uint? value = null) : Exception(code.ToString())
{
    public ProtocolErrorCode Code { get; } = code;
    public uint? Value { get; } = value;
}
