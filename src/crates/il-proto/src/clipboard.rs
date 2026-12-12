use crate::{
    file_clipboard::{FileClipboardMessage, FileClipboardOffer},
    ProtocolError, ProtocolReader, ProtocolWriter, MAX_MESSAGE_LENGTH,
};

pub const TEXT_FORMAT: u32 = 0;
pub const BITMAP_FORMAT: u32 = 2;
pub const PNG_FORMAT: u32 = 3;
pub const LEGACY_NATIVE_TEXT_FORMAT: u32 = 3;
pub const FILE_OFFER_FORMAT: u32 = 0x494C_4643;

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum ClipboardImage {
    Bitmap(Vec<u8>),
    Png(Vec<u8>),
}

impl ClipboardImage {
    pub fn format(&self) -> u32 {
        match self {
            Self::Bitmap(_) => BITMAP_FORMAT,
            Self::Png(_) => PNG_FORMAT,
        }
    }

    pub fn data(&self) -> &[u8] {
        match self {
            Self::Bitmap(data) | Self::Png(data) => data,
        }
    }
}

#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct ClipboardSnapshot {
    pub text: Option<String>,
    pub file_offer: Option<FileClipboardOffer>,
    pub image: Option<ClipboardImage>,
}

impl ClipboardSnapshot {
    pub fn text(text: impl Into<String>) -> Self {
        Self {
            text: Some(text.into()),
            ..Self::default()
        }
    }

    pub fn is_empty(&self) -> bool {
        self.text.is_none() && self.file_offer.is_none() && self.image.is_none()
    }
}

pub fn encode_text(text: &str, use_legacy_text: bool) -> Vec<u8> {
    let mut writer = ProtocolWriter::new();
    writer.write_u32(1);
    writer.write_u32(if use_legacy_text {
        LEGACY_NATIVE_TEXT_FORMAT
    } else {
        TEXT_FORMAT
    });
    writer.write_data(text.as_bytes());
    writer.data()
}

pub fn encode(
    snapshot: &ClipboardSnapshot,
    use_legacy_text: bool,
) -> Result<Vec<u8>, ProtocolError> {
    let mut formats: Vec<(u32, Vec<u8>)> = Vec::new();
    if let Some(text) = &snapshot.text {
        formats.push((
            if use_legacy_text {
                LEGACY_NATIVE_TEXT_FORMAT
            } else {
                TEXT_FORMAT
            },
            text.as_bytes().to_vec(),
        ));
    }
    if let Some(offer) = &snapshot.file_offer {
        let data = FileClipboardMessage::Offer(offer.clone())
            .encode()
            .map_err(|error| ProtocolError::InvalidMessage(error.to_string()))?;
        formats.push((FILE_OFFER_FORMAT, data));
    }
    if let Some(image) = &snapshot.image {
        formats.push((image.format(), image.data().to_vec()));
    }

    let mut writer = ProtocolWriter::new();
    writer.write_u32(formats.len() as u32);
    for (format, data) in formats {
        writer.write_u32(format);
        writer.write_data(&data);
    }
    Ok(writer.data())
}

pub fn decode(payload: &[u8], allow_legacy_text: bool) -> Option<ClipboardSnapshot> {
    let mut reader = ProtocolReader::new(payload);
    let count = reader.read_u32().ok()?;
    let mut text = None;
    let mut file_offer = None;
    let mut image = None;

    for _ in 0..count {
        let format = reader.read_u32().ok()?;
        let data = reader.read_data(MAX_MESSAGE_LENGTH).ok()?;
        match format {
            TEXT_FORMAT => {
                if text.is_none() {
                    text = String::from_utf8(data).ok();
                }
            }
            LEGACY_NATIVE_TEXT_FORMAT if allow_legacy_text => {
                if text.is_none() {
                    text = String::from_utf8(data).ok();
                }
            }
            BITMAP_FORMAT => {
                if image.is_none() {
                    image = Some(ClipboardImage::Bitmap(data));
                }
            }
            PNG_FORMAT => {
                if image.is_none() {
                    image = Some(ClipboardImage::Png(data));
                }
            }
            FILE_OFFER_FORMAT => {
                file_offer =
                    file_offer
                        .take()
                        .or_else(|| match FileClipboardMessage::decode(&data) {
                            Ok(FileClipboardMessage::Offer(offer)) => Some(offer),
                            _ => None,
                        });
            }
            _ => {}
        }
    }

    if text.is_none() && file_offer.is_none() && image.is_none() {
        return None;
    }
    Some(ClipboardSnapshot {
        text,
        file_offer,
        image,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::file_clipboard::{FileClipboardItem, FileClipboardItemKind};
    use uuid::Uuid;

    #[test]
    fn text_roundtrip() {
        let payload = encode_text("hello", false);
        let snapshot = decode(&payload, false).unwrap();
        assert_eq!(snapshot.text.as_deref(), Some("hello"));
        assert!(snapshot.file_offer.is_none());
        assert!(snapshot.image.is_none());
    }

    #[test]
    fn legacy_text_only_decodes_when_allowed() {
        let payload = encode_text("legacy", true);
        let current = decode(&payload, false).unwrap();
        assert!(current.text.is_none());
        assert!(matches!(current.image, Some(ClipboardImage::Png(_))));
        assert_eq!(
            decode(&payload, true).unwrap().text.as_deref(),
            Some("legacy")
        );
    }

    #[test]
    fn image_and_file_offer_roundtrip() {
        let item = FileClipboardItem::new(
            Uuid::new_v4(),
            "a.txt".into(),
            FileClipboardItemKind::File,
            1,
            None,
            None,
        )
        .unwrap();
        let offer = FileClipboardOffer::new(Uuid::new_v4(), vec![item]).unwrap();
        let snapshot = ClipboardSnapshot {
            text: Some("fallback".into()),
            file_offer: Some(offer),
            image: Some(ClipboardImage::Png(vec![1, 2, 3])),
        };
        let payload = encode(&snapshot, false).unwrap();
        let decoded = decode(&payload, false).unwrap();
        assert_eq!(decoded, snapshot);
    }

    #[test]
    fn unknown_format_is_skipped() {
        let mut writer = ProtocolWriter::new();
        writer.write_u32(2);
        writer.write_u32(0xDEAD_BEEF);
        writer.write_data(b"ignored");
        writer.write_u32(TEXT_FORMAT);
        writer.write_data(b"kept");
        let decoded = decode(&writer.data(), false).unwrap();
        assert_eq!(decoded.text.as_deref(), Some("kept"));
    }
}
