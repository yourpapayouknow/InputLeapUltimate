use base64::Engine;
use serde::{Deserialize, Serialize};
use serde_json::json;
use std::fmt;
use uuid::Uuid;

pub const QUIC_MAXIMUM_MESSAGE_SIZE: usize = 1024 * 1024;
pub const QUIC_CHUNK_SIZE: usize = 64 * 1024;
pub const QUIC_MAXIMUM_FILE_SIZE: u64 = 256 * 1024 * 1024;
pub const QUIC_ALPN: &[u8] = b"inputleap-file";

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum QuicWireError {
    MessageTooLarge,
    InvalidMessage(String),
    InvalidManifest(String),
    InvalidChunk,
}

impl fmt::Display for QuicWireError {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::MessageTooLarge => formatter.write_str("QUIC message too large"),
            Self::InvalidMessage(message) => formatter.write_str(message),
            Self::InvalidManifest(message) => formatter.write_str(message),
            Self::InvalidChunk => formatter.write_str("invalid QUIC chunk"),
        }
    }
}

impl std::error::Error for QuicWireError {}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct FileManifest {
    #[serde(rename = "fileName")]
    pub file_name: String,
    #[serde(rename = "relativePath")]
    pub relative_path: String,
    #[serde(rename = "fileSize")]
    pub file_size: u64,
    pub sha256: String,
    #[serde(rename = "transferID", skip_serializing_if = "Option::is_none")]
    pub transfer_id: Option<Uuid>,
}

impl FileManifest {
    pub fn validate(self) -> Result<Self, QuicWireError> {
        if self.file_name.trim().is_empty() || self.relative_path.trim().is_empty() {
            return Err(QuicWireError::InvalidManifest("empty manifest path".into()));
        }
        if self.sha256.len() != 64 {
            return Err(QuicWireError::InvalidManifest(
                "invalid manifest sha256".into(),
            ));
        }
        if self.file_size > QUIC_MAXIMUM_FILE_SIZE {
            return Err(QuicWireError::InvalidManifest("file too large".into()));
        }
        if self.relative_path.starts_with('/')
            || self.relative_path.starts_with('\\')
            || self.relative_path.contains(':')
        {
            return Err(QuicWireError::InvalidManifest(
                "absolute manifest path".into(),
            ));
        }
        if self
            .relative_path
            .split(['/', '\\'])
            .any(|part| part == "." || part == "..")
        {
            return Err(QuicWireError::InvalidManifest(
                "unsafe manifest path".into(),
            ));
        }
        Ok(self)
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum QuicFileMessage {
    Offer(Vec<FileManifest>),
    Accept,
    Reject(String),
    Chunk { offset: u64, data: Vec<u8> },
    Complete { sha256: String },
    Cancel,
}

impl QuicFileMessage {
    pub fn encode(&self) -> Result<Vec<u8>, QuicWireError> {
        let payload = match self {
            Self::Offer(manifests) => {
                if manifests.is_empty() {
                    return Err(QuicWireError::InvalidManifest("empty offer".into()));
                }
                let manifests: Vec<serde_json::Value> = manifests
                    .iter()
                    .cloned()
                    .map(|manifest| {
                        manifest.validate().and_then(|manifest| {
                            serde_json::to_value(manifest)
                                .map_err(|error| QuicWireError::InvalidMessage(error.to_string()))
                        })
                    })
                    .collect::<Result<_, _>>()?;
                json!({ "offer": { "manifest": manifests } })
            }
            Self::Accept => json!({ "accept": {} }),
            Self::Reject(reason) => json!({ "reject": { "reason": reason } }),
            Self::Chunk { offset, data } => {
                if data.len() > QUIC_CHUNK_SIZE {
                    return Err(QuicWireError::InvalidChunk);
                }
                json!({
                    "chunk": {
                        "offset": offset,
                        "data": base64::engine::general_purpose::STANDARD.encode(data)
                    }
                })
            }
            Self::Complete { sha256 } => {
                if sha256.len() != 64 {
                    return Err(QuicWireError::InvalidMessage("invalid checksum".into()));
                }
                json!({ "complete": { "sha256": sha256 } })
            }
            Self::Cancel => json!({ "cancel": {} }),
        };
        let encoded = serde_json::to_vec(&payload)
            .map_err(|error| QuicWireError::InvalidMessage(error.to_string()))?;
        if encoded.len() > QUIC_MAXIMUM_MESSAGE_SIZE {
            return Err(QuicWireError::MessageTooLarge);
        }
        Ok(encoded)
    }

    pub fn decode(payload: &[u8]) -> Result<Self, QuicWireError> {
        if payload.is_empty() || payload.len() > QUIC_MAXIMUM_MESSAGE_SIZE {
            return Err(QuicWireError::MessageTooLarge);
        }
        let value: serde_json::Value = serde_json::from_slice(payload)
            .map_err(|error| QuicWireError::InvalidMessage(error.to_string()))?;
        let object = value
            .as_object()
            .ok_or_else(|| QuicWireError::InvalidMessage("QUIC message is not an object".into()))?;
        if object.len() != 1 {
            return Err(QuicWireError::InvalidMessage(
                "QUIC message must have one key".into(),
            ));
        }
        let (kind, body) = object.iter().next().unwrap();
        let body = body
            .as_object()
            .ok_or_else(|| QuicWireError::InvalidMessage("QUIC body is not an object".into()))?;
        match kind.as_str() {
            "offer" => {
                let manifests = body
                    .get("manifest")
                    .and_then(|value| value.as_array())
                    .ok_or_else(|| QuicWireError::InvalidMessage("missing manifest".into()))?;
                let manifests = manifests
                    .iter()
                    .cloned()
                    .map(|value| {
                        serde_json::from_value::<FileManifest>(value)
                            .map_err(|error| QuicWireError::InvalidMessage(error.to_string()))?
                            .validate()
                    })
                    .collect::<Result<Vec<_>, _>>()?;
                Ok(Self::Offer(manifests))
            }
            "accept" => Ok(Self::Accept),
            "reject" => Ok(Self::Reject(
                body.get("reason")
                    .and_then(|value| value.as_str())
                    .ok_or_else(|| QuicWireError::InvalidMessage("missing reject reason".into()))?
                    .to_owned(),
            )),
            "chunk" => {
                let offset = body
                    .get("offset")
                    .and_then(|value| value.as_u64())
                    .ok_or_else(|| QuicWireError::InvalidMessage("missing chunk offset".into()))?;
                let encoded = body
                    .get("data")
                    .and_then(|value| value.as_str())
                    .ok_or_else(|| QuicWireError::InvalidMessage("missing chunk data".into()))?;
                let data = base64::engine::general_purpose::STANDARD
                    .decode(encoded)
                    .map_err(|_| QuicWireError::InvalidChunk)?;
                if data.len() > QUIC_CHUNK_SIZE {
                    return Err(QuicWireError::InvalidChunk);
                }
                Ok(Self::Chunk { offset, data })
            }
            "complete" => {
                let sha256 = body
                    .get("sha256")
                    .and_then(|value| value.as_str())
                    .ok_or_else(|| QuicWireError::InvalidMessage("missing checksum".into()))?;
                if sha256.len() != 64 {
                    return Err(QuicWireError::InvalidMessage("invalid checksum".into()));
                }
                Ok(Self::Complete {
                    sha256: sha256.to_owned(),
                })
            }
            "cancel" => Ok(Self::Cancel),
            _ => Err(QuicWireError::InvalidMessage(format!(
                "unknown QUIC message: {kind}"
            ))),
        }
    }

    pub fn frame(&self) -> Result<Vec<u8>, QuicWireError> {
        let payload = self.encode()?;
        let mut framed = Vec::with_capacity(4 + payload.len());
        framed.extend_from_slice(&(payload.len() as u32).to_be_bytes());
        framed.extend_from_slice(&payload);
        Ok(framed)
    }
}

pub fn validate_message_length(header: [u8; 4]) -> Result<usize, QuicWireError> {
    let length = u32::from_be_bytes(header) as usize;
    if length == 0 || length > QUIC_MAXIMUM_MESSAGE_SIZE {
        return Err(QuicWireError::InvalidMessage(
            "invalid QUIC frame length".into(),
        ));
    }
    Ok(length)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn manifest() -> FileManifest {
        FileManifest {
            file_name: "a.txt".into(),
            relative_path: "a.txt".into(),
            file_size: 3,
            sha256: "a".repeat(64),
            transfer_id: Some(Uuid::new_v4()),
        }
    }

    #[test]
    fn roundtrips_messages() {
        let messages = vec![
            QuicFileMessage::Offer(vec![manifest()]),
            QuicFileMessage::Accept,
            QuicFileMessage::Reject("no".into()),
            QuicFileMessage::Chunk {
                offset: 0,
                data: vec![1, 2, 3],
            },
            QuicFileMessage::Complete {
                sha256: "b".repeat(64),
            },
            QuicFileMessage::Cancel,
        ];
        for message in messages {
            let encoded = message.encode().unwrap();
            assert_eq!(QuicFileMessage::decode(&encoded).unwrap(), message);
        }
    }

    #[test]
    fn rejects_unsafe_manifest() {
        let mut manifest = manifest();
        manifest.relative_path = "../a.txt".into();
        assert!(manifest.validate().is_err());
    }

    #[test]
    fn frame_prefixes_length() {
        let message = QuicFileMessage::Accept;
        let framed = message.frame().unwrap();
        let length = u32::from_be_bytes([framed[0], framed[1], framed[2], framed[3]]) as usize;
        assert_eq!(length, framed.len() - 4);
        assert_eq!(
            validate_message_length([framed[0], framed[1], framed[2], framed[3]]).unwrap(),
            length
        );
    }
}
