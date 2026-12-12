use std::fmt;

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum ProtocolError {
    InvalidMessageLength(u32),
    EndOfStream,
    FormatMismatch,
    StringTooLong(u32),
    ListTooLong(u32),
    UnknownMessageCode(String),
    InvalidUtf8,
    InvalidMessage(String),
}

impl fmt::Display for ProtocolError {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::InvalidMessageLength(length) => {
                write!(formatter, "invalid message length: {length}")
            }
            Self::EndOfStream => formatter.write_str("unexpected end of stream"),
            Self::FormatMismatch => formatter.write_str("wire format mismatch"),
            Self::StringTooLong(length) => write!(formatter, "string too long: {length}"),
            Self::ListTooLong(length) => write!(formatter, "list too long: {length}"),
            Self::UnknownMessageCode(code) => write!(formatter, "unknown message code: {code}"),
            Self::InvalidUtf8 => formatter.write_str("invalid UTF-8"),
            Self::InvalidMessage(message) => formatter.write_str(message),
        }
    }
}

impl std::error::Error for ProtocolError {}
