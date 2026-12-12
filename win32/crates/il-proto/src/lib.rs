pub mod clipboard;
pub mod error;
pub mod file_clipboard;
pub mod message;
pub mod quic_wire;
pub mod reader;

pub use clipboard::{ClipboardImage, ClipboardSnapshot};
pub use error::ProtocolError;
pub use file_clipboard::{
    FileClipboardArchiveFormat, FileClipboardError, FileClipboardItem, FileClipboardItemKind,
    FileClipboardMessage, FileClipboardOffer, FileClipboardRequest,
};
pub use message::Message;
pub use reader::{frame_payload, PacketStreamFilter, ProtocolReader, ProtocolWriter};

pub const PROTOCOL_MAJOR: u16 = 1;
pub const PROTOCOL_MINOR: u16 = 8;
pub const FILE_CLIPBOARD_MINOR: u16 = 7;
pub const ATOMIC_CLIPBOARD_MINOR: u16 = 8;

pub const MAX_MESSAGE_LENGTH: u32 = 4 * 1024 * 1024;
pub const MAX_STRING_LENGTH: u32 = 1024 * 1024;
pub const MAX_LIST_LENGTH: u32 = 1024 * 1024;
