use anyhow::{anyhow, Context, Result};
use il_proto::quic_wire::{
    validate_message_length, FileManifest, QuicFileMessage, QUIC_ALPN, QUIC_CHUNK_SIZE,
    QUIC_MAXIMUM_FILE_SIZE, QUIC_MAXIMUM_MESSAGE_SIZE,
};
use sha2::{Digest, Sha256};
use std::path::{Path, PathBuf};
use std::sync::Arc;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::sync::broadcast;
use uuid::Uuid;

#[derive(Debug, Clone)]
pub struct ReceivedFile {
    pub transfer_id: Option<Uuid>,
    pub path: PathBuf,
}

fn log(message: &str) {
    crate::log(message);
}

async fn read_message(recv: &mut quinn::RecvStream) -> Result<QuicFileMessage> {
    let mut header = [0u8; 4];
    recv.read_exact(&mut header).await?;
    let length = validate_message_length(header)?;
    if length > QUIC_MAXIMUM_MESSAGE_SIZE {
        return Err(anyhow!("QUIC message too large"));
    }
    let mut payload = vec![0u8; length];
    recv.read_exact(&mut payload).await?;
    Ok(QuicFileMessage::decode(&payload)?)
}

async fn write_message(send: &mut quinn::SendStream, message: &QuicFileMessage) -> Result<()> {
    let frame = message.frame()?;
    send.write_all(&frame).await?;
    Ok(())
}

async fn sha256_file(path: &Path) -> Result<String> {
    let mut file = tokio::fs::File::open(path).await?;
    let mut hasher = Sha256::new();
    let mut buffer = vec![0u8; 64 * 1024];
    loop {
        let count = file.read(&mut buffer).await?;
        if count == 0 {
            break;
        }
        hasher.update(&buffer[..count]);
    }
    Ok(hex::encode(hasher.finalize()))
}

pub async fn start_receiver(
    identity: crate::tls::Identity,
    trusted: Vec<[u8; 32]>,
    cache: PathBuf,
    events: broadcast::Sender<ReceivedFile>,
) -> Result<()> {
    let (_bound, accept_loop) =
        listen_at(identity, trusted, cache, events, "0.0.0.0:24801".parse()?)?;
    /* 监听在 accept 循环里进行。循环意外结束意味着文件链路已断，
     * 必须返回错误，由上层 5 秒重试重新拉起。*/
    match accept_loop.await {
        Ok(()) => Err(anyhow!("quic accept loop ended")),
        Err(error) => Err(anyhow!("quic accept loop aborted: {error}")),
    }
}

// 返回实际绑定地址，隔离测试使用系统分配的回环端口。
pub(crate) fn listen_at(
    identity: crate::tls::Identity,
    trusted: Vec<[u8; 32]>,
    cache: PathBuf,
    events: broadcast::Sender<ReceivedFile>,
    address: std::net::SocketAddr,
) -> Result<(std::net::SocketAddr, tokio::task::JoinHandle<()>)> {
    let tls = crate::tls::quic_server_config(identity, trusted)?;
    let quic = quinn::crypto::rustls::QuicServerConfig::try_from(tls)?;
    let server = quinn::ServerConfig::with_crypto(Arc::new(quic));
    let endpoint = quinn::Endpoint::server(server, address)?;
    let bound = endpoint.local_addr()?;
    log(&format!("quic: receiver listening on {bound}"));
    let accept_loop = tokio::spawn(async move {
        while let Some(connecting) = endpoint.accept().await {
            let events = events.clone();
            let cache = cache.clone();
            tokio::spawn(async move {
                let connection = match connecting.await {
                    Ok(connection) => connection,
                    Err(error) => {
                        log(&format!("quic: accept failed: {error}"));
                        return;
                    }
                };
                if let Err(error) = handle_connection(connection, cache, events).await {
                    log(&format!("quic: transfer failed: {error:#}"));
                }
            });
        }
    });
    Ok((bound, accept_loop))
}

async fn handle_connection(
    connection: quinn::Connection,
    cache: PathBuf,
    events: broadcast::Sender<ReceivedFile>,
) -> Result<()> {
    let (mut send, mut recv) = connection.accept_bi().await?;
    let offer = read_message(&mut recv).await?;
    let manifest = match offer {
        QuicFileMessage::Offer(mut manifests) if manifests.len() == 1 => {
            manifests.remove(0).validate()?
        }
        _ => {
            write_message(&mut send, &QuicFileMessage::Reject("Invalid offer".into()))
                .await
                .ok();
            return Err(anyhow!("invalid QUIC offer"));
        }
    };
    if manifest.file_size > QUIC_MAXIMUM_FILE_SIZE {
        write_message(&mut send, &QuicFileMessage::Reject("File too large".into()))
            .await
            .ok();
        return Err(anyhow!("oversized QUIC file"));
    }
    let file_name = Path::new(&manifest.file_name)
        .file_name()
        .and_then(|name| name.to_str())
        .map(|name| name.to_string())
        .ok_or_else(|| anyhow!("unsafe file name"))?;
    if file_name.is_empty() || file_name == "." || file_name == ".." {
        return Err(anyhow!("unsafe file name"));
    }
    let directory = match manifest.transfer_id {
        Some(id) => cache.join(id.to_string()),
        None => cache.clone(),
    };
    tokio::fs::create_dir_all(&directory).await?;
    // 每项有独立的 UUID 目录，缓存只需与 Windows 的末尾字符规则一致。
    let final_path = directory.join(crate::filehost::win_name(&file_name));
    let temp_path = directory.join(format!(".inputleap_tmp_{}", Uuid::new_v4()));
    write_message(&mut send, &QuicFileMessage::Accept).await?;

    let mut file = Some(tokio::fs::File::create(&temp_path).await?);
    let mut received: u64 = 0;
    let mut result = anyhow!("QUIC transfer ended unexpectedly");
    loop {
        let message = match read_message(&mut recv).await {
            Ok(message) => message,
            Err(error) => {
                result = error;
                break;
            }
        };
        match message {
            QuicFileMessage::Chunk { offset, data } => {
                if offset != received
                    || received.saturating_add(data.len() as u64) > manifest.file_size
                {
                    result = anyhow!("invalid QUIC chunk");
                    break;
                }
                let next = received + data.len() as u64;
                if data.len() > QUIC_CHUNK_SIZE {
                    result = anyhow!("oversized QUIC chunk");
                    break;
                }
                if let Err(error) = file.as_mut().unwrap().write_all(&data).await {
                    result = error.into();
                    break;
                }
                received = next;
            }
            QuicFileMessage::Complete { sha256 } => {
                if received != manifest.file_size || sha256 != manifest.sha256 {
                    result = anyhow!("invalid QUIC completion");
                    break;
                }
                match file.as_mut().unwrap().flush().await {
                    Ok(()) => {}
                    Err(error) => {
                        result = error.into();
                        break;
                    }
                }
                drop(file.take());
                let actual = sha256_file(&temp_path).await?;
                if actual != manifest.sha256 {
                    result = anyhow!("QUIC checksum mismatch");
                    break;
                }
                tokio::fs::rename(&temp_path, &final_path).await?;
                let _ = events.send(ReceivedFile {
                    transfer_id: manifest.transfer_id,
                    path: final_path.clone(),
                });
                write_message(
                    &mut send,
                    &QuicFileMessage::Complete {
                        sha256: manifest.sha256,
                    },
                )
                .await?;
                // 通知落盘后再等待完成帧送达，防止提前释放连接导致对端重复发送。
                send.finish()?;
                if tokio::time::timeout(std::time::Duration::from_secs(2), send.stopped())
                    .await
                    .is_err()
                {
                    log("quic: completion acknowledgement timed out");
                }
                return Ok(());
            }
            QuicFileMessage::Cancel => {
                result = anyhow!("QUIC transfer cancelled");
                break;
            }
            _ => {}
        }
    }
    drop(file);
    let _ = tokio::fs::remove_file(&temp_path).await;
    Err(result)
}

pub async fn send_file(
    identity: crate::tls::Identity,
    trusted: Vec<[u8; 32]>,
    source: PathBuf,
    host: &str,
    transfer_id: Option<Uuid>,
) -> Result<()> {
    let remote = tokio::net::lookup_host(format!("{host}:24801"))
        .await
        .context("resolve QUIC remote")?
        .next()
        .ok_or_else(|| anyhow!("QUIC remote address not found"))?;
    send_to(identity, trusted, source, remote, transfer_id).await
}

// 与回环测试共享完整的握手、分块校验及完成确认。
pub(crate) async fn send_to(
    identity: crate::tls::Identity,
    trusted: Vec<[u8; 32]>,
    source: PathBuf,
    remote: std::net::SocketAddr,
    transfer_id: Option<Uuid>,
) -> Result<()> {
    let tls = crate::tls::quic_client_config(identity, trusted)?;
    let quic = quinn::crypto::rustls::QuicClientConfig::try_from(tls)?;
    let mut client = quinn::Endpoint::client("0.0.0.0:0".parse::<std::net::SocketAddr>()?)?;
    client.set_default_client_config(quinn::ClientConfig::new(Arc::new(quic)));
    let alpn = std::str::from_utf8(QUIC_ALPN).context("QUIC ALPN is not UTF-8")?;
    let connection = client.connect(remote, alpn)?.await?;
    let (mut send, mut recv) = connection.open_bi().await?;
    let file_size = tokio::fs::metadata(&source).await?.len();
    if file_size > QUIC_MAXIMUM_FILE_SIZE {
        return Err(anyhow!("file too large for QUIC"));
    }
    let sha256 = sha256_file(&source).await?;
    let file_name = source
        .file_name()
        .and_then(|name| name.to_str())
        .ok_or_else(|| anyhow!("invalid file name"))?
        .to_string();
    let manifest = FileManifest {
        file_name: file_name.clone(),
        relative_path: file_name,
        file_size,
        sha256: sha256.clone(),
        transfer_id,
    };
    write_message(&mut send, &QuicFileMessage::Offer(vec![manifest])).await?;
    match read_message(&mut recv).await? {
        QuicFileMessage::Accept => {}
        QuicFileMessage::Reject(reason) => return Err(anyhow!("QUIC rejected: {reason}")),
        _ => return Err(anyhow!("unexpected QUIC response")),
    }
    let mut file = tokio::fs::File::open(&source).await?;
    let mut offset: u64 = 0;
    let mut buffer = vec![0u8; QUIC_CHUNK_SIZE];
    loop {
        let count = file.read(&mut buffer).await?;
        if count == 0 {
            break;
        }
        write_message(
            &mut send,
            &QuicFileMessage::Chunk {
                offset,
                data: buffer[..count].to_vec(),
            },
        )
        .await?;
        offset += count as u64;
    }
    write_message(
        &mut send,
        &QuicFileMessage::Complete {
            sha256: sha256.clone(),
        },
    )
    .await?;
    match read_message(&mut recv).await? {
        QuicFileMessage::Complete { sha256: received } if received == sha256 => {}
        _ => return Err(anyhow!("QUIC acknowledgement mismatch")),
    }
    let _ = send.finish();
    Ok(())
}
