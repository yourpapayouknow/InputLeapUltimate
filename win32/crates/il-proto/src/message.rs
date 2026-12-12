use crate::{
    frame_payload, ProtocolError, ProtocolReader, ProtocolWriter, MAX_LIST_LENGTH,
    MAX_MESSAGE_LENGTH, PROTOCOL_MAJOR, PROTOCOL_MINOR,
};

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Message {
    Hello {
        major: u16,
        minor: u16,
    },
    HelloBack {
        major: u16,
        minor: u16,
        client_name: String,
    },
    NoOp,
    Close,
    Enter {
        x: u16,
        y: u16,
        seq_num: u32,
        mask: u16,
    },
    Leave,
    ClipboardGrabbed {
        id: u8,
        seq_num: u32,
    },
    Screensaver {
        on: u8,
    },
    ResetOptions,
    InfoAck,
    QueryInfo,
    KeyDown {
        key: u16,
        mask: u16,
        button: u16,
    },
    KeyRepeat {
        key: u16,
        mask: u16,
        count: u16,
        button: u16,
    },
    KeyUp {
        key: u16,
        mask: u16,
        button: u16,
    },
    MouseDown {
        button: u8,
    },
    MouseUp {
        button: u8,
    },
    MouseMove {
        x: u16,
        y: u16,
    },
    MouseRelative {
        dx: i16,
        dy: i16,
    },
    MouseWheel {
        x_delta: i16,
        y_delta: i16,
    },
    Clipboard {
        id: u8,
        seq_num: u32,
        mark: u8,
        data: Vec<u8>,
    },
    Info {
        x: u16,
        y: u16,
        w: u16,
        h: u16,
        warp: u16,
        mx: u16,
        my: u16,
    },
    SetOptions {
        options: Vec<u32>,
    },
    FileTransfer {
        mark: u8,
        data: Vec<u8>,
    },
    DragInfo {
        file_count: u16,
        data: Vec<u8>,
    },
    FileClipboard {
        data: Vec<u8>,
    },
    Incompatible {
        major: u16,
        minor: u16,
    },
    Busy,
    Unknown,
    Bad,
    KeepAlive,
}

const HELLO_PREFIX: &[u8] = b"Barrier";

impl Message {
    pub fn decode(payload: &[u8]) -> Result<Self, ProtocolError> {
        if payload.len() >= HELLO_PREFIX.len() && &payload[..HELLO_PREFIX.len()] == HELLO_PREFIX {
            let mut reader = ProtocolReader::new(&payload[HELLO_PREFIX.len()..]);
            let major = reader.read_u16()?;
            let minor = reader.read_u16()?;
            if reader.bytes_remaining() > 0 {
                return Ok(Self::HelloBack {
                    major,
                    minor,
                    client_name: reader.read_string()?,
                });
            }
            return Ok(Self::Hello { major, minor });
        }

        let mut reader = ProtocolReader::new(payload);
        let code = reader.read_raw(4)?;
        let code = std::str::from_utf8(code).map_err(|_| ProtocolError::FormatMismatch)?;
        match code {
            "CNOP" => Ok(Self::NoOp),
            "CBYE" => Ok(Self::Close),
            "CINN" => Ok(Self::Enter {
                x: reader.read_u16()?,
                y: reader.read_u16()?,
                seq_num: reader.read_u32()?,
                mask: reader.read_u16()?,
            }),
            "COUT" => Ok(Self::Leave),
            "CCLP" => Ok(Self::ClipboardGrabbed {
                id: reader.read_u8()?,
                seq_num: reader.read_u32()?,
            }),
            "CSEC" => Ok(Self::Screensaver {
                on: reader.read_u8()?,
            }),
            "CROP" => Ok(Self::ResetOptions),
            "CIAK" => Ok(Self::InfoAck),
            "QINF" => Ok(Self::QueryInfo),
            "DKDN" => Ok(Self::KeyDown {
                key: reader.read_u16()?,
                mask: reader.read_u16()?,
                button: reader.read_u16()?,
            }),
            "DKRP" => Ok(Self::KeyRepeat {
                key: reader.read_u16()?,
                mask: reader.read_u16()?,
                count: reader.read_u16()?,
                button: reader.read_u16()?,
            }),
            "DKUP" => Ok(Self::KeyUp {
                key: reader.read_u16()?,
                mask: reader.read_u16()?,
                button: reader.read_u16()?,
            }),
            "DMDN" => Ok(Self::MouseDown {
                button: reader.read_u8()?,
            }),
            "DMUP" => Ok(Self::MouseUp {
                button: reader.read_u8()?,
            }),
            "DMMV" => Ok(Self::MouseMove {
                x: reader.read_u16()?,
                y: reader.read_u16()?,
            }),
            "DMRM" => Ok(Self::MouseRelative {
                dx: reader.read_i16()?,
                dy: reader.read_i16()?,
            }),
            "DMWM" => Ok(Self::MouseWheel {
                x_delta: reader.read_i16()?,
                y_delta: reader.read_i16()?,
            }),
            "DCLP" => Ok(Self::Clipboard {
                id: reader.read_u8()?,
                seq_num: reader.read_u32()?,
                mark: reader.read_u8()?,
                data: reader.read_data(MAX_MESSAGE_LENGTH)?,
            }),
            "DINF" => Ok(Self::Info {
                x: reader.read_u16()?,
                y: reader.read_u16()?,
                w: reader.read_u16()?,
                h: reader.read_u16()?,
                warp: reader.read_u16()?,
                mx: reader.read_u16()?,
                my: reader.read_u16()?,
            }),
            "DSOP" => {
                let count = reader.read_u32()?;
                if count as u64 * 4 > MAX_LIST_LENGTH as u64 {
                    return Err(ProtocolError::ListTooLong(count));
                }
                let mut options = Vec::with_capacity(count as usize);
                for _ in 0..count {
                    options.push(reader.read_u32()?);
                }
                Ok(Self::SetOptions { options })
            }
            "DFTR" => Ok(Self::FileTransfer {
                mark: reader.read_u8()?,
                data: reader.read_data(MAX_LIST_LENGTH)?,
            }),
            "DDRG" => Ok(Self::DragInfo {
                file_count: reader.read_u16()?,
                data: reader.read_data(MAX_LIST_LENGTH)?,
            }),
            "DFCB" => Ok(Self::FileClipboard {
                data: reader.read_data(MAX_LIST_LENGTH)?,
            }),
            "EICV" => Ok(Self::Incompatible {
                major: reader.read_u16()?,
                minor: reader.read_u16()?,
            }),
            "EBSY" => Ok(Self::Busy),
            "EUNK" => Ok(Self::Unknown),
            "EBAD" => Ok(Self::Bad),
            "CALV" => Ok(Self::KeepAlive),
            other => Err(ProtocolError::UnknownMessageCode(other.to_owned())),
        }
    }

    pub fn encode_payload(&self) -> Vec<u8> {
        let mut writer = ProtocolWriter::new();
        match self {
            Self::Hello { major, minor } => {
                writer.write_raw(HELLO_PREFIX);
                writer.write_u16(*major);
                writer.write_u16(*minor);
            }
            Self::HelloBack {
                major,
                minor,
                client_name,
            } => {
                writer.write_raw(HELLO_PREFIX);
                writer.write_u16(*major);
                writer.write_u16(*minor);
                writer.write_string(client_name);
            }
            Self::NoOp => writer.write_raw(b"CNOP"),
            Self::Close => writer.write_raw(b"CBYE"),
            Self::Enter {
                x,
                y,
                seq_num,
                mask,
            } => {
                writer.write_raw(b"CINN");
                writer.write_u16(*x);
                writer.write_u16(*y);
                writer.write_u32(*seq_num);
                writer.write_u16(*mask);
            }
            Self::Leave => writer.write_raw(b"COUT"),
            Self::ClipboardGrabbed { id, seq_num } => {
                writer.write_raw(b"CCLP");
                writer.write_u8(*id);
                writer.write_u32(*seq_num);
            }
            Self::Screensaver { on } => {
                writer.write_raw(b"CSEC");
                writer.write_u8(*on);
            }
            Self::ResetOptions => writer.write_raw(b"CROP"),
            Self::InfoAck => writer.write_raw(b"CIAK"),
            Self::QueryInfo => writer.write_raw(b"QINF"),
            Self::KeyDown { key, mask, button } => {
                writer.write_raw(b"DKDN");
                writer.write_u16(*key);
                writer.write_u16(*mask);
                writer.write_u16(*button);
            }
            Self::KeyRepeat {
                key,
                mask,
                count,
                button,
            } => {
                writer.write_raw(b"DKRP");
                writer.write_u16(*key);
                writer.write_u16(*mask);
                writer.write_u16(*count);
                writer.write_u16(*button);
            }
            Self::KeyUp { key, mask, button } => {
                writer.write_raw(b"DKUP");
                writer.write_u16(*key);
                writer.write_u16(*mask);
                writer.write_u16(*button);
            }
            Self::MouseDown { button } => {
                writer.write_raw(b"DMDN");
                writer.write_u8(*button);
            }
            Self::MouseUp { button } => {
                writer.write_raw(b"DMUP");
                writer.write_u8(*button);
            }
            Self::MouseMove { x, y } => {
                writer.write_raw(b"DMMV");
                writer.write_u16(*x);
                writer.write_u16(*y);
            }
            Self::MouseRelative { dx, dy } => {
                writer.write_raw(b"DMRM");
                writer.write_i16(*dx);
                writer.write_i16(*dy);
            }
            Self::MouseWheel { x_delta, y_delta } => {
                writer.write_raw(b"DMWM");
                writer.write_i16(*x_delta);
                writer.write_i16(*y_delta);
            }
            Self::Clipboard {
                id,
                seq_num,
                mark,
                data,
            } => {
                writer.write_raw(b"DCLP");
                writer.write_u8(*id);
                writer.write_u32(*seq_num);
                writer.write_u8(*mark);
                writer.write_data(data);
            }
            Self::Info {
                x,
                y,
                w,
                h,
                warp,
                mx,
                my,
            } => {
                writer.write_raw(b"DINF");
                for value in [x, y, w, h, warp, mx, my] {
                    writer.write_u16(*value);
                }
            }
            Self::SetOptions { options } => {
                writer.write_raw(b"DSOP");
                writer.write_u32(options.len() as u32);
                for option in options {
                    writer.write_u32(*option);
                }
            }
            Self::FileTransfer { mark, data } => {
                writer.write_raw(b"DFTR");
                writer.write_u8(*mark);
                writer.write_data(data);
            }
            Self::DragInfo { file_count, data } => {
                writer.write_raw(b"DDRG");
                writer.write_u16(*file_count);
                writer.write_data(data);
            }
            Self::FileClipboard { data } => {
                writer.write_raw(b"DFCB");
                writer.write_data(data);
            }
            Self::Incompatible { major, minor } => {
                writer.write_raw(b"EICV");
                writer.write_u16(*major);
                writer.write_u16(*minor);
            }
            Self::Busy => writer.write_raw(b"EBSY"),
            Self::Unknown => writer.write_raw(b"EUNK"),
            Self::Bad => writer.write_raw(b"EBAD"),
            Self::KeepAlive => writer.write_raw(b"CALV"),
        }
        writer.data()
    }

    pub fn encode_framed(&self) -> Vec<u8> {
        frame_payload(&self.encode_payload())
    }

    pub fn hello_default() -> Self {
        Self::Hello {
            major: PROTOCOL_MAJOR,
            minor: PROTOCOL_MINOR,
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn decodes_greeting_without_name() {
        let payload = Message::Hello { major: 1, minor: 6 }.encode_payload();
        assert_eq!(
            Message::decode(&payload).unwrap(),
            Message::Hello { major: 1, minor: 6 }
        );
    }

    #[test]
    fn decodes_greeting_with_name() {
        let payload = Message::HelloBack {
            major: 1,
            minor: 8,
            client_name: "mac".into(),
        }
        .encode_payload();
        assert_eq!(
            Message::decode(&payload).unwrap(),
            Message::HelloBack {
                major: 1,
                minor: 8,
                client_name: "mac".into()
            }
        );
    }

    #[test]
    fn rejects_unknown_code() {
        let error = Message::decode(b"XXXX").unwrap_err();
        assert_eq!(error, ProtocolError::UnknownMessageCode("XXXX".into()));
    }

    #[test]
    fn roundtrips_all_variants() {
        let messages = vec![
            Message::NoOp,
            Message::Close,
            Message::Enter {
                x: 1,
                y: 2,
                seq_num: 3,
                mask: 4,
            },
            Message::Leave,
            Message::ClipboardGrabbed { id: 1, seq_num: 2 },
            Message::Screensaver { on: 1 },
            Message::ResetOptions,
            Message::InfoAck,
            Message::QueryInfo,
            Message::KeyDown {
                key: 0x41,
                mask: 3,
                button: 30,
            },
            Message::KeyRepeat {
                key: 0x41,
                mask: 3,
                count: 2,
                button: 30,
            },
            Message::KeyUp {
                key: 0x41,
                mask: 3,
                button: 30,
            },
            Message::MouseDown { button: 1 },
            Message::MouseUp { button: 1 },
            Message::MouseMove { x: 65534, y: 258 },
            Message::MouseRelative { dx: -3, dy: 4 },
            Message::MouseWheel {
                x_delta: 120,
                y_delta: -120,
            },
            Message::Clipboard {
                id: 1,
                seq_num: 2,
                mark: 1,
                data: b"ab".to_vec(),
            },
            Message::Info {
                x: 65535,
                y: 2,
                w: 3,
                h: 4,
                warp: 5,
                mx: 6,
                my: 7,
            },
            Message::SetOptions {
                options: vec![1, 2, 3],
            },
            Message::FileTransfer {
                mark: 1,
                data: b"xyz".to_vec(),
            },
            Message::DragInfo {
                file_count: 2,
                data: b"a\nb".to_vec(),
            },
            Message::FileClipboard {
                data: b"{}".to_vec(),
            },
            Message::Incompatible { major: 1, minor: 5 },
            Message::Busy,
            Message::Unknown,
            Message::Bad,
            Message::KeepAlive,
        ];
        for message in messages {
            let framed = message.encode_framed();
            let mut filter = crate::PacketStreamFilter::new();
            filter.append(&framed);
            let payload = filter.pop_next_packet().unwrap().unwrap();
            assert_eq!(Message::decode(&payload).unwrap(), message);
        }
    }
}
