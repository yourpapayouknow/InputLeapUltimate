use serde::{Deserialize, Serialize};
use std::fmt;
use uuid::Uuid;

pub const FILE_CLIPBOARD_VERSION: u8 = 1;
pub const MAXIMUM_ENCODED_SIZE: usize = 256 * 1024;
pub const MAXIMUM_ITEMS: usize = 256;
pub const MAXIMUM_NAME_BYTES: usize = 1024;

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum FileClipboardError {
    InvalidVersion,
    InvalidMessage,
    InvalidIdentifier,
    InvalidItemName,
    TooManyItems,
}

impl fmt::Display for FileClipboardError {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        formatter.write_str(match self {
            Self::InvalidVersion => "invalid file clipboard version",
            Self::InvalidMessage => "invalid file clipboard message",
            Self::InvalidIdentifier => "invalid file clipboard identifier",
            Self::InvalidItemName => "invalid file clipboard item name",
            Self::TooManyItems => "too many file clipboard items",
        })
    }
}

impl std::error::Error for FileClipboardError {}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum FileClipboardItemKind {
    File,
    Directory,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum FileClipboardArchiveFormat {
    Zip,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct FileClipboardItem {
    pub id: Uuid,
    pub name: String,
    pub kind: FileClipboardItemKind,
    pub size: u64,
    pub modified_at_milliseconds: Option<i64>,
    pub archive_format: Option<FileClipboardArchiveFormat>,
}

impl FileClipboardItem {
    pub fn new(
        id: Uuid,
        name: String,
        kind: FileClipboardItemKind,
        size: u64,
        modified_at_milliseconds: Option<i64>,
        archive_format: Option<FileClipboardArchiveFormat>,
    ) -> Result<Self, FileClipboardError> {
        if name.is_empty()
            || name == "."
            || name == ".."
            || name.len() > MAXIMUM_NAME_BYTES
            || name.contains('/')
            || name.contains('\\')
            || name.contains('\0')
        {
            return Err(FileClipboardError::InvalidItemName);
        }
        if (kind == FileClipboardItemKind::Directory) != archive_format.is_some() {
            return Err(FileClipboardError::InvalidMessage);
        }
        Ok(Self {
            id,
            name,
            kind,
            size,
            modified_at_milliseconds,
            archive_format,
        })
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct FileClipboardOffer {
    pub id: Uuid,
    pub items: Vec<FileClipboardItem>,
}

impl FileClipboardOffer {
    pub fn new(id: Uuid, items: Vec<FileClipboardItem>) -> Result<Self, FileClipboardError> {
        validate_ids(items.iter().map(|item| item.id))?;
        Ok(Self { id, items })
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct FileClipboardRequest {
    pub offer_id: Uuid,
    pub item_ids: Vec<Uuid>,
}

impl FileClipboardRequest {
    pub fn new(offer_id: Uuid, item_ids: Vec<Uuid>) -> Result<Self, FileClipboardError> {
        validate_ids(item_ids.iter().copied())?;
        Ok(Self { offer_id, item_ids })
    }
}

fn validate_ids(ids: impl Iterator<Item = Uuid>) -> Result<(), FileClipboardError> {
    let ids: Vec<Uuid> = ids.collect();
    if ids.is_empty() || ids.len() > MAXIMUM_ITEMS {
        return Err(FileClipboardError::TooManyItems);
    }
    let unique: std::collections::HashSet<_> = ids.iter().collect();
    if unique.len() != ids.len() {
        return Err(FileClipboardError::InvalidIdentifier);
    }
    Ok(())
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum FileClipboardMessage {
    Offer(FileClipboardOffer),
    Request(FileClipboardRequest),
    Cancel(FileClipboardRequest),
}

impl FileClipboardMessage {
    pub fn encode(&self) -> Result<Vec<u8>, FileClipboardError> {
        let wire = match self {
            Self::Offer(offer) => WireMessage {
                version: FILE_CLIPBOARD_VERSION,
                kind: "offer".into(),
                offer_id: offer.id,
                items: Some(offer.items.iter().map(WireItem::from).collect()),
                item_ids: None,
            },
            Self::Request(request) => WireMessage {
                version: FILE_CLIPBOARD_VERSION,
                kind: "request".into(),
                offer_id: request.offer_id,
                items: None,
                item_ids: Some(request.item_ids.clone()),
            },
            Self::Cancel(request) => WireMessage {
                version: FILE_CLIPBOARD_VERSION,
                kind: "cancel".into(),
                offer_id: request.offer_id,
                items: None,
                item_ids: Some(request.item_ids.clone()),
            },
        };
        let data = serde_json::to_vec(&wire).map_err(|_| FileClipboardError::InvalidMessage)?;
        if data.len() > MAXIMUM_ENCODED_SIZE {
            return Err(FileClipboardError::TooManyItems);
        }
        Ok(data)
    }

    pub fn decode(data: &[u8]) -> Result<Self, FileClipboardError> {
        if data.len() > MAXIMUM_ENCODED_SIZE {
            return Err(FileClipboardError::TooManyItems);
        }
        let wire: WireMessage =
            serde_json::from_slice(data).map_err(|_| FileClipboardError::InvalidMessage)?;
        if wire.version != FILE_CLIPBOARD_VERSION {
            return Err(FileClipboardError::InvalidVersion);
        }
        match wire.kind.as_str() {
            "offer" => {
                let items = wire
                    .items
                    .ok_or(FileClipboardError::InvalidMessage)?
                    .into_iter()
                    .map(WireItem::into_item)
                    .collect::<Result<Vec<_>, _>>()?;
                if wire.item_ids.is_some() {
                    return Err(FileClipboardError::InvalidMessage);
                }
                Ok(Self::Offer(FileClipboardOffer::new(wire.offer_id, items)?))
            }
            "request" | "cancel" => {
                if wire.items.is_some() {
                    return Err(FileClipboardError::InvalidMessage);
                }
                let request = FileClipboardRequest::new(
                    wire.offer_id,
                    wire.item_ids.ok_or(FileClipboardError::InvalidMessage)?,
                )?;
                Ok(if wire.kind == "request" {
                    Self::Request(request)
                } else {
                    Self::Cancel(request)
                })
            }
            _ => Err(FileClipboardError::InvalidMessage),
        }
    }
}

#[derive(Serialize, Deserialize)]
struct WireMessage {
    version: u8,
    #[serde(rename = "type")]
    kind: String,
    #[serde(rename = "offerID")]
    offer_id: Uuid,
    #[serde(skip_serializing_if = "Option::is_none")]
    items: Option<Vec<WireItem>>,
    #[serde(rename = "itemIDs", skip_serializing_if = "Option::is_none")]
    item_ids: Option<Vec<Uuid>>,
}

#[derive(Serialize, Deserialize)]
struct WireItem {
    id: Uuid,
    name: String,
    kind: FileClipboardItemKind,
    size: u64,
    #[serde(
        rename = "modifiedAtMilliseconds",
        skip_serializing_if = "Option::is_none"
    )]
    modified_at_milliseconds: Option<i64>,
    #[serde(rename = "archiveFormat", skip_serializing_if = "Option::is_none")]
    archive_format: Option<FileClipboardArchiveFormat>,
}

impl From<&FileClipboardItem> for WireItem {
    fn from(item: &FileClipboardItem) -> Self {
        Self {
            id: item.id,
            name: item.name.clone(),
            kind: item.kind,
            size: item.size,
            modified_at_milliseconds: item.modified_at_milliseconds,
            archive_format: item.archive_format,
        }
    }
}

impl WireItem {
    fn into_item(self) -> Result<FileClipboardItem, FileClipboardError> {
        FileClipboardItem::new(
            self.id,
            self.name,
            self.kind,
            self.size,
            self.modified_at_milliseconds,
            self.archive_format,
        )
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn file_item() -> FileClipboardItem {
        FileClipboardItem::new(
            Uuid::new_v4(),
            "a.txt".into(),
            FileClipboardItemKind::File,
            42,
            Some(1_700_000_000_000),
            None,
        )
        .unwrap()
    }

    #[test]
    fn offer_roundtrip() {
        let offer = FileClipboardOffer::new(Uuid::new_v4(), vec![file_item()]).unwrap();
        let message = FileClipboardMessage::Offer(offer);
        let encoded = message.encode().unwrap();
        assert_eq!(FileClipboardMessage::decode(&encoded).unwrap(), message);
    }

    #[test]
    fn directory_requires_zip() {
        let error = FileClipboardItem::new(
            Uuid::new_v4(),
            "dir".into(),
            FileClipboardItemKind::Directory,
            0,
            None,
            None,
        )
        .unwrap_err();
        assert_eq!(error, FileClipboardError::InvalidMessage);
    }

    #[test]
    fn rejects_unsafe_names() {
        for name in ["", ".", "..", "a/b", "a\\b", "a\0b"] {
            let error = FileClipboardItem::new(
                Uuid::new_v4(),
                name.into(),
                FileClipboardItemKind::File,
                0,
                None,
                None,
            )
            .unwrap_err();
            assert_eq!(error, FileClipboardError::InvalidItemName);
        }
    }
}
