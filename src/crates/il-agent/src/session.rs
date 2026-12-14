use anyhow::{anyhow, Context, Result};
use il_proto::{
    FileClipboardItemKind, FileClipboardMessage, FileClipboardOffer, FileClipboardRequest, Message,
    PacketStreamFilter,
};
use std::collections::{HashMap, HashSet};
use std::path::{Path, PathBuf};
use std::time::{Duration, Instant};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::TcpStream;
use tokio::sync::broadcast;
use tokio_rustls::TlsConnector;
use uuid::Uuid;

/* 单次拉取等待 QUIC 的上限：超过即认定本次拉取卡死，释放 offer。*/
const PULL_STALL: std::time::Duration = std::time::Duration::from_secs(30);

use crate::clipboard::{self, LocalFileOffer};
use crate::filehost::{self, Host};
use crate::input::{self, InputInjector};
use crate::ipc;
use crate::quic::{self, ReceivedFile};
use crate::secure;
use crate::settings::{settings_path, Settings};
use crate::tls;

const MAXIMUM_TRANSFER_SIZE: u64 = 256 * 1024 * 1024;

static CLIENT_READY_ONCE: std::sync::atomic::AtomicBool =
    std::sync::atomic::AtomicBool::new(false);

pub(crate) fn client_was_ready() -> bool {
    CLIENT_READY_ONCE.load(std::sync::atomic::Ordering::SeqCst)
}

fn log(message: &str) {
    crate::log(message);
}

fn ssl_directory() -> PathBuf {
    settings_path()
        .parent()
        .map(|parent| parent.join("SSL"))
        .unwrap_or_else(|| PathBuf::from("SSL"))
}

pub(crate) fn outgoing_cache_directory() -> PathBuf {
    let base = crate::settings::data_dir().map(PathBuf::from).unwrap_or_else(|| {
        let base = std::env::var("LOCALAPPDATA").unwrap_or_else(|_| "C:\\".into());
        PathBuf::from(base).join("InputLeap")
    });
    base.join("Transfers").join("outgoing")
}

async fn send<W: AsyncWriteExt + Unpin>(writer: &mut W, message: &Message) -> Result<()> {
    writer.write_all(&message.encode_framed()).await?;
    Ok(())
}

pub(crate) fn clipboard_snapshot(
    snapshot: &il_proto::ClipboardSnapshot,
    files_enabled: bool,
) -> il_proto::ClipboardSnapshot {
    if files_enabled {
        snapshot.clone()
    } else {
        il_proto::ClipboardSnapshot {
            text: snapshot.text.clone(),
            file_offer: None,
            image: snapshot.image.clone(),
        }
    }
}

fn heartbeat_duration(options: &[u32]) -> Option<Duration> {
    let (pairs, _) = options.as_chunks::<2>();
    for pair in pairs {
        if pair[0] == 0x4841_5254 && pair[1] > 0 {
            return Some(Duration::from_millis(pair[1] as u64));
        }
    }
    None
}

pub(crate) struct IncomingOffer {
    pub(crate) offer: FileClipboardOffer,
    pub(crate) directory: PathBuf,
    pub(crate) pending: HashSet<Uuid>,
    pub(crate) ready: HashMap<Uuid, PathBuf>,
    pub(crate) created_at: Instant,
    pub(crate) pulling_since: Option<Instant>,
    pub(crate) peer: Option<Uuid>,
    host: Option<Host>,
}

pub(crate) async fn handle_remote_offer<W: AsyncWriteExt + Unpin>(
    offer: FileClipboardOffer,
    enabled: bool,
    peer: Option<Uuid>,
    transfer_directory: &Path,
    writer: &mut W,
    incoming: &mut HashMap<Uuid, IncomingOffer>,
) -> Result<()> {
    if !enabled || offer.items.is_empty() {
        return Ok(());
    }
    if incoming.contains_key(&offer.id) {
        return Ok(());
    }
    // 同时只允许一个剪贴板承诺，避免上一批迟到的 HDROP 覆盖新清单。
    cancel_incoming(writer, incoming).await?;
    let directory = transfer_directory.join(offer.id.to_string());
    match Host::start(&offer) {
        Ok(Some(host)) => {
            log(&format!("filehost: offered {} ({} items)", offer.id, offer.items.len()));
            incoming.insert(
                offer.id,
                IncomingOffer {
                    offer,
                    directory,
                    peer,
                    host: Some(host),
                    pending: HashSet::new(),
                    ready: HashMap::new(),
                    created_at: Instant::now(),
                    pulling_since: None,
                },
            );
            return Ok(());
        }
        Ok(None) => {}
        Err(error) => {
            log(&format!("filehost: launch failed, using HDROP: {error:#}"));
            crate::tray_notify("文件宿主不可用，已切换为预下载");
        }
    }
    tokio::fs::create_dir_all(&directory).await?;
    let item_ids: Vec<Uuid> = offer.items.iter().map(|item| item.id).collect();
    let request = FileClipboardRequest::new(offer.id, item_ids)?;
    let data = FileClipboardMessage::Request(request).encode()?;
    if let Err(error) = send(writer, &Message::FileClipboard { data }).await {
        let _ = tokio::fs::remove_dir_all(&directory).await;
        return Err(error);
    }
    log(&format!(
        "client: file offer {} requesting {} item(s)",
        offer.id,
        offer.items.len()
    ));
    crate::tray_notify(&format!("正在接收 {} 个文件…", offer.items.len()));
    let pending: HashSet<Uuid> = offer.items.iter().map(|item| item.id).collect();
    incoming.insert(
        offer.id,
        IncomingOffer {
            offer,
            directory,
            peer,
            host: None,
            pending,
            ready: HashMap::new(),
            created_at: Instant::now(),
            pulling_since: None,
        },
    );
    Ok(())
}

// 仅取消还没有收到的条目，包括尚未发出下载请求的虚拟文件。
fn remaining(entry: &IncomingOffer) -> Option<FileClipboardRequest> {
    let ids = entry.offer.items.iter()
        .filter(|item| !entry.ready.contains_key(&item.id))
        .map(|item| item.id).collect();
    FileClipboardRequest::new(entry.offer.id, ids).ok()
}

// 等待宿主按索引取流；会话读、QUIC 到达和心跳均可唤醒各自的分支。
pub(crate) async fn next_pull(
    incoming: &mut HashMap<Uuid, IncomingOffer>,
) -> (Option<Uuid>, Option<Message>) {
    let Some(entry) = incoming.values_mut().find(|e| e.host.is_some()) else {
        return std::future::pending().await;
    };
    let host = entry.host.as_mut().unwrap();
    let peer = entry.peer;
    let id = entry.offer.id;
    /* 发布后固定 LIFETIME 到期；单次拉取另有 PULL_STALL 上限，
     * 传输卡死时不会一直占着 offer。*/
    let deadline = match entry.pulling_since {
        Some(since) => tokio::time::Instant::from_std(since + PULL_STALL),
        None => tokio::time::Instant::from_std(entry.created_at + filehost::LIFETIME),
    };
    let action = match tokio::time::timeout_at(deadline, host.pulls.recv()).await {
        Ok(Some(pull)) => {
            entry.pulling_since = Some(Instant::now());
            let Some(item) = entry.offer.items.get(pull.index) else {
                let _ = pull.reply.send(None);
                return (peer, None);
            };
            entry.pulling_since = None;
            if let Some(path) = entry.ready.get(&item.id) {
                let _ = pull.reply.send(Some(path.clone()));
                return (peer, None);
            }
            entry.pending.insert(item.id);
            host.waiting = Some((item.id, pull.reply));
            log(&format!("filehost: request {id} index={}", pull.index));
            FileClipboardRequest::new(id, vec![item.id]).ok().map(FileClipboardMessage::Request)
        }
        result => {
            if result.is_err() && !entry.pending.is_empty() {
                crate::tray_notify("文件接收超时，请重新复制");
            }
            log(&format!("filehost: retired {id}, expired={}", result.is_err()));
            let cancel = remaining(entry).map(FileClipboardMessage::Cancel);
            incoming.remove(&id);
            cancel
        }
    };
    (peer, action.and_then(|m| m.encode().ok()).map(|data| Message::FileClipboard { data }))
}

// 对端拒绝单项时唤醒对应的 GetData，允许同一清单下次重试。
pub(crate) fn remote_cancel(
    request: FileClipboardRequest,
    incoming: &mut HashMap<Uuid, IncomingOffer>,
) -> Result<()> {
    if let Some(entry) = incoming.get_mut(&request.offer_id) {
        for id in request.item_ids {
            if entry.pending.remove(&id) {
                if let Some(host) = &mut entry.host {
                    host.finish(id, None);
                }
            }
        }
    }
    maybe_publish(request.offer_id, incoming)
}

pub(crate) async fn handle_received_file(
    file: ReceivedFile,
    incoming: &mut HashMap<Uuid, IncomingOffer>,
) -> Result<()> {
    let Some(transfer_id) = file.transfer_id else {
        return Ok(());
    };
    let Some(offer_id) = incoming
        .iter()
        .find(|(_, entry)| {
            entry.pending.contains(&transfer_id) || entry.ready.contains_key(&transfer_id)
        })
        .map(|(id, _)| *id)
    else {
        return Ok(());
    };
    let entry = incoming.get_mut(&offer_id).unwrap();
    let item = entry
        .offer
        .items
        .iter()
        .find(|item| item.id == transfer_id)
        .cloned();
    let Some(item) = item else {
        return Ok(());
    };
    // QUIC 已核对传输摘要，虚拟文件还需与清单大小一致，且必须有在途请求。
    if let Some(host) = &mut entry.host {
        if entry.pending.remove(&transfer_id) {
            let valid = tokio::fs::metadata(&file.path).await
                .is_ok_and(|m| m.is_file() && m.len() == item.size);
            if valid {
                entry.ready.insert(transfer_id, file.path.clone());
            }
            /* 单项完成不延长 offer 生命周期，只结束本次拉取。 */
            entry.pulling_since = None;
            host.finish(transfer_id, valid.then_some(file.path));
        }
        return Ok(());
    }
    let resolved = if item.kind == FileClipboardItemKind::Directory {
        let expected = item.name.clone();
        let directory = entry.directory.clone();
        let archive = file.path.clone();
        match tokio::task::spawn_blocking(move || {
            extract_zip(&archive, &directory.join("expanded"), &expected)
        })
        .await?
        {
            Ok(path) => path,
            Err(error) => {
                log(&format!(
                    "client: extract failed for {}: {error:#}",
                    item.name
                ));
                entry.pending.remove(&transfer_id);
                maybe_publish(offer_id, incoming)?;
                return Ok(());
            }
        }
    } else {
        file.path
    };
    entry.pending.remove(&transfer_id);
    entry.ready.insert(transfer_id, resolved);
    maybe_publish(offer_id, incoming)?;
    Ok(())
}

pub(crate) fn maybe_publish(offer_id: Uuid, incoming: &mut HashMap<Uuid, IncomingOffer>) -> Result<()> {
    let Some(entry) = incoming.get(&offer_id) else {
        return Ok(());
    };
    if entry.host.is_some() || !entry.pending.is_empty() {
        return Ok(());
    }
    let mut paths = Vec::new();
    for item in &entry.offer.items {
        if let Some(path) = entry.ready.get(&item.id) {
            paths.push(path.clone());
        }
    }
    let entry = incoming.remove(&offer_id).unwrap();
    if paths.is_empty() {
        log("client: file offer completed without usable files");
        return Ok(());
    }
    let published = paths.len();
    clipboard::request_write_files(paths);
    crate::tray_notify(&format!("{published} 个文件已就绪，可直接粘贴"));
    log(&format!(
        "client: published {published} file(s) from offer {}",
        entry.offer.id
    ));
    Ok(())
}

pub(crate) async fn expire_incoming(
    incoming: &mut HashMap<Uuid, IncomingOffer>,
    max_age: Duration,
) {
    /* 传输挂起（对端不回包/网断）90 秒即回收，防止粘贴端无限等待。 */
    let pending_timeout = Duration::from_secs(90);
    let expired: Vec<Uuid> = incoming
        .iter()
        .filter(|(_, entry)| {
            if entry.host.is_some() {
                return false; // next_pull 负责虚拟文件到期和 Cancel。
            }
            let age = entry.created_at.elapsed();
            if entry.pending.is_empty() {
                age > max_age
            } else {
                age > pending_timeout
            }
        })
        .map(|(id, _)| *id)
        .collect();
    for id in expired {
        if let Some(entry) = incoming.remove(&id) {
            let had_pending = !entry.pending.is_empty();
            log(&format!("file offer {} expired", id));
            let _ = tokio::fs::remove_dir_all(entry.directory).await;
            if had_pending {
                crate::tray_notify("文件接收超时，请重新在 Mac 上复制");
            }
        }
    }
}

pub(crate) async fn cancel_incoming<W: AsyncWriteExt + Unpin>(
    writer: &mut W,
    incoming: &mut HashMap<Uuid, IncomingOffer>,
) -> Result<()> {
    if incoming.is_empty() {
        return Ok(());
    }
    let mut pending = Vec::new();
    let mut directories = Vec::new();
    for entry in incoming.values() {
        pending.push(remaining(entry));
        if entry.host.is_none() {
            directories.push(entry.directory.clone());
        }
    }
    incoming.clear();
    for request in pending.into_iter().flatten() {
        let data = FileClipboardMessage::Cancel(request).encode()?;
        send(writer, &Message::FileClipboard { data }).await?;
    }
    for directory in directories {
        let _ = tokio::fs::remove_dir_all(directory).await;
    }
    Ok(())
}

/* 请求里有本地不存在的条目 → 立即回 Cancel，避免对端粘贴永久阻塞。 */
pub(crate) fn unsatisfied_request(
    request: &FileClipboardRequest,
    local_files: &HashMap<Uuid, LocalFileOffer>,
) -> Option<FileClipboardRequest> {
    let missing: Vec<Uuid> = match local_files.get(&request.offer_id) {
        None => request.item_ids.clone(),
        Some(local) => request
            .item_ids
            .iter()
            .copied()
            .filter(|id| !local.paths.contains_key(id))
            .collect(),
    };
    if missing.is_empty() {
        return None;
    }
    FileClipboardRequest::new(request.offer_id, missing).ok()
}

pub(crate) fn spawn_send_requested(
    request: FileClipboardRequest,
    local_files: &HashMap<Uuid, LocalFileOffer>,
    host: &str,
    trusted_file: &str,
) {
    let Some(local) = local_files.get(&request.offer_id) else {
        log("client: file request for unknown offer");
        return;
    };
    let mut items = Vec::new();
    for item_id in &request.item_ids {
        let Some(path) = local.paths.get(item_id).cloned() else {
            continue;
        };
        let Some(item) = local
            .offer
            .items
            .iter()
            .find(|item| item.id == *item_id)
            .cloned()
        else {
            continue;
        };
        items.push((*item_id, path, item));
    }
    let host = host.to_string();
    let trusted_file = trusted_file.to_string();
    for (item_id, path, item) in items {
        let host = host.clone();
        let trusted_file = trusted_file.clone();
        tokio::spawn(async move {
            let result: Result<()> = async {
                let ssl = ssl_directory();
                let identity = tls::load_identity(&ssl.join("InputLeap.pem"))?;
                let trusted =
                    tls::read_fingerprints(&ssl.join("Fingerprints").join(&trusted_file))?;
                let mut cleanup: Option<PathBuf> = None;
                let source = if item.kind == FileClipboardItemKind::Directory {
                    let archive_directory = outgoing_cache_directory().join(item_id.to_string());
                    tokio::fs::create_dir_all(&archive_directory).await?;
                    let archive = archive_directory.join(format!("{}.zip", item.name));
                    let source = path.clone();
                    let target = archive.clone();
                    tokio::task::spawn_blocking(move || create_zip(&source, &target)).await??;
                    cleanup = Some(archive_directory);
                    archive
                } else {
                    path.clone()
                };
                let send_result =
                    quic::send_file(identity, trusted, source, &host, Some(item_id)).await;
                if let Some(directory) = cleanup {
                    let _ = tokio::fs::remove_dir_all(directory).await;
                }
                send_result
            }
            .await;
            match result {
                Ok(()) => log(&format!("client: sent file item {item_id}")),
                Err(error) => log(&format!(
                    "client: send file item {item_id} failed: {error:#}"
                )),
            }
        });
    }
}

pub(crate) async fn connect_once(
    settings: &Settings,
    events: &mut broadcast::Receiver<ReceivedFile>,
) -> Result<()> {
    CLIENT_READY_ONCE.store(false, std::sync::atomic::Ordering::SeqCst);
    let host = settings.server_host.trim().to_string();
    let address = format!("{host}:{}", settings.port);
    let tcp = TcpStream::connect(&address)
        .await
        .with_context(|| format!("connect {address}"))?;
    tcp.set_nodelay(true)?;
    let stream = if settings.use_tls {
        let ssl = ssl_directory();
        let identity = tls::load_identity(&ssl.join("InputLeap.pem"))?;
        let trusted = tls::read_fingerprints(&ssl.join("Fingerprints").join("TrustedServers.txt"))?;
        let config = tls::control_client_config(identity, trusted)?;
        let connector = TlsConnector::from(config);
        tls::ControlStream::ClientTls(
            connector
                .connect(tls::server_name(&host)?, tcp)
                .await
                .context("TLS handshake")?,
        )
    } else {
        tls::ControlStream::Plain(tcp)
    };
    let (mut reader, mut writer) = tokio::io::split(stream);
    let mut filter = PacketStreamFilter::new();
    let mut buffer = [0u8; 8192];
    let mut negotiated_minor: Option<u16> = None;
    let mut clip_events = clipboard::subscribe();
    let mut injector = InputInjector::new();
    let mut local_files: HashMap<Uuid, LocalFileOffer> = HashMap::new();
    let mut incoming: HashMap<Uuid, IncomingOffer> = HashMap::new();
    let mut deadline = Instant::now() + Duration::from_secs(5);
    let mut ready = false;

    log(&format!("client: connected {address}"));
    ipc::client_state(true, false, None);

    loop {
        let now = Instant::now();
        if now >= deadline {
            injector.release_all();
            return Err(anyhow!("control keepalive expired"));
        }
        let wait = deadline
            .saturating_duration_since(now)
            .min(Duration::from_millis(200));

        let read = tokio::select! {
            result = reader.read(&mut buffer) => Some(result),
            _ = tokio::time::sleep(wait) => None,
            (_, message) = next_pull(&mut incoming) => {
                if let Some(message) = message {
                    send(&mut writer, &message).await?;
                }
                None
            }
            event = events.recv() => {
                match event {
                    Ok(file) => {
                        if let Err(error) = handle_received_file(file, &mut incoming).await {
                            log(&format!("client: file event failed: {error:#}"));
                        }
                    }
                    Err(broadcast::error::RecvError::Lagged(_)) => cancel_incoming(&mut writer, &mut incoming).await?,
                    Err(broadcast::error::RecvError::Closed) => return Err(anyhow!("QUIC receiver closed")),
                }
                None
            }
        };
        match read {
            Some(Ok(0)) => return Err(anyhow!("control stream closed")),
            Some(Ok(count)) => {
                deadline = Instant::now() + Duration::from_secs(5);
                filter.append(&buffer[..count]);
                while let Some(payload) = filter.pop_next_packet()? {
                    let message = Message::decode(&payload)?;
                    match message {
                        Message::Hello { major, minor } => {
                            if major != 1 {
                                return Err(anyhow!("incompatible server major {major}"));
                            }
                            let minor = minor.min(il_proto::PROTOCOL_MINOR);
                            negotiated_minor = Some(minor);
                            send(
                                &mut writer,
                                &Message::HelloBack {
                                    major: 1,
                                    minor,
                                    client_name: settings.screen_name(),
                                },
                            )
                            .await?;
                            log(&format!("client: hello minor={minor}"));
                        }
                        Message::QueryInfo => {
                            let (width, height) = injector.protocol_size();
                            send(
                                &mut writer,
                                &Message::Info {
                                    x: 0,
                                    y: 0,
                                    w: width,
                                    h: height,
                                    warp: 0,
                                    mx: width / 2,
                                    my: height / 2,
                                },
                            )
                            .await?;
                        }
                        Message::SetOptions { options } => {
                            if let Some(heartbeat) = heartbeat_duration(&options) {
                                deadline = Instant::now() + heartbeat * 3;
                            }
                            if !ready {
                                ready = true;
                                CLIENT_READY_ONCE.store(true, std::sync::atomic::Ordering::SeqCst);
                                ipc::client_state(true, true, None);
                                clipboard::request_force_refresh();
                                log(&format!("client: ready options={options:?}"));
                            }
                        }
                        Message::KeepAlive => {
                            send(&mut writer, &Message::KeepAlive).await?;
                            send(&mut writer, &Message::NoOp).await?;
                        }
                        Message::Close | Message::Bad => {
                            return Err(anyhow!("server closed the session"));
                        }
                        Message::Incompatible { major, minor } => {
                            return Err(anyhow!("server incompatible {major}.{minor}"));
                        }
                        Message::Clipboard { data, .. } => {
                            let minor = negotiated_minor.unwrap_or(0);
                            if let Some(snapshot) = il_proto::clipboard::decode(
                                &data,
                                minor == il_proto::FILE_CLIPBOARD_MINOR,
                            ) {
                                if !settings.clipboard_sharing_enabled {
                                    continue;
                                }
                                if let Some(offer) = snapshot.file_offer {
                                    handle_remote_offer(
                                        offer,
                                        settings.file_transfer_enabled,
                                        None,
                                        &settings.transfer_directory(),
                                        &mut writer,
                                        &mut incoming,
                                    )
                                    .await?;
                                } else if let Some(image) = &snapshot.image {
                                    cancel_incoming(&mut writer, &mut incoming).await?;
                                    clipboard::request_write_image(image.clone());
                                } else if let Some(text) = &snapshot.text {
                                    cancel_incoming(&mut writer, &mut incoming).await?;
                                    clipboard::request_write_text(text.clone());
                                } else {
                                    /* 快照为空（对端清空了剪贴板或只有不支持的类型）：
                                     * 撤下仍挂在剪贴板上的虚拟文件，避免粘贴拿到过期内容。*/
                                    cancel_incoming(&mut writer, &mut incoming).await?;
                                }
                            }
                        }
                        Message::FileClipboard { data } => {
                            if !settings.clipboard_sharing_enabled {
                                continue;
                            }
                            if let Ok(message) = FileClipboardMessage::decode(&data) {
                                match message {
                                    FileClipboardMessage::Offer(offer) => {
                                        handle_remote_offer(
                                            offer,
                                            settings.file_transfer_enabled,
                                            None,
                                            &settings.transfer_directory(),
                                            &mut writer,
                                            &mut incoming,
                                        )
                                        .await?;
                                    }
                                    FileClipboardMessage::Request(request) => {
                                        if let Some(cancel) = unsatisfied_request(&request, &local_files) {
                                            if let Ok(data) = FileClipboardMessage::Cancel(cancel).encode() {
                                                send(&mut writer, &Message::FileClipboard { data }).await?;
                                            }
                                        } else {
                                            spawn_send_requested(
                                                request,
                                                &local_files,
                                                &settings.server_host,
                                                "TrustedServers.txt",
                                            );
                                        }
                                    }
                                    FileClipboardMessage::Cancel(request) => {
                                        log(&format!(
                                            "client: cancel {} item(s)",
                                            request.item_ids.len()
                                        ));
                                        remote_cancel(request, &mut incoming)?;
                                    }
                                }
                            }
                        }
                        Message::Screensaver { on } => {
                            if settings.synchronize_screensavers {
                                if on != 0 {
                                    crate::screensaver::activate();
                                    log("client: screensaver on");
                                } else {
                                    crate::screensaver::deactivate();
                                    log("client: screensaver off");
                                }
                            }
                        }
                        input_message @ (Message::Enter { .. }
                        | Message::Leave
                        | Message::KeyDown { .. }
                        | Message::KeyRepeat { .. }
                        | Message::KeyUp { .. }
                        | Message::MouseDown { .. }
                        | Message::MouseUp { .. }
                        | Message::MouseMove { .. }
                        | Message::MouseRelative { .. }
                        | Message::MouseWheel { .. }) => {
                            if secure::is_connected() {
                                /* SYSTEM worker 跟随活动桌面注入：覆盖 UIPI 管理员窗口与 UAC 安全桌面，
                                 * 同时避免安全桌面期间把默认桌面的隐藏光标注入挪走。 */
                                secure::send(&input_message);
                            } else {
                                injector.apply(&input_message);
                            }
                        }
                        _ => {}
                    }
                }
            }
            Some(Err(error)) => return Err(error).context("read control stream"),
            None => {}
        }
        expire_incoming(&mut incoming, Duration::from_secs(24 * 60 * 60)).await;

        if input::take_display_change() {
            injector.refresh_display();
            let (width, height) = injector.protocol_size();
            send(
                &mut writer,
                &Message::Info {
                    x: 0,
                    y: 0,
                    w: width,
                    h: height,
                    warp: 0,
                    mx: width / 2,
                    my: height / 2,
                },
            )
            .await?;
            log(&format!("client: display changed {}x{}", width, height));
        }

        if ready {
            while let Ok(clipboard::ClipboardEvent::Local(local)) = clip_events.try_recv() {
                cancel_incoming(&mut writer, &mut incoming).await?;
                if !settings.clipboard_sharing_enabled {
                    continue;
                }
                let minor = negotiated_minor.unwrap_or(0);
                /* 只保留当前剪贴板的文件 offer，新一次复制取代旧的。 */
                local_files.clear();
                if settings.file_transfer_enabled {
                    if let Some(files) = &local.files {
                        local_files.insert(
                            files.offer.id,
                            LocalFileOffer {
                                offer: files.offer.clone(),
                                paths: files.paths.clone(),
                            },
                        );
                    }
                }
                let snapshot = clipboard_snapshot(&local.snapshot, settings.file_transfer_enabled);
                log(&format!(
                    "client: clipboard out text={} image={} files={}",
                    snapshot.text.is_some(),
                    snapshot.image.is_some(),
                    snapshot.file_offer.is_some()
                ));
                let max_size = settings.clipboard_sharing_max_size as usize;
                let within_limit = |data: &[u8]| max_size == 0 || data.len() <= max_size;
                if minor >= il_proto::ATOMIC_CLIPBOARD_MINOR {
                    let data = il_proto::clipboard::encode(&snapshot, false)?;
                    if !within_limit(&data) {
                        log(&format!("client: clipboard {} bytes exceeds limit", data.len()));
                        continue;
                    }
                    send(
                        &mut writer,
                        &Message::Clipboard {
                            id: 0,
                            seq_num: 0,
                            mark: 0,
                            data,
                        },
                    )
                    .await?;
                } else if minor == il_proto::FILE_CLIPBOARD_MINOR {
                    if settings.file_transfer_enabled {
                        if let Some(files) = &local.files {
                            let message = FileClipboardMessage::Offer(files.offer.clone());
                            if let Ok(data) = message.encode() {
                                send(&mut writer, &Message::FileClipboard { data }).await?;
                            }
                        }
                    }
                    if let Some(text) = &snapshot.text {
                        let data = il_proto::clipboard::encode_text(text, true);
                        if within_limit(&data) {
                            send(
                                &mut writer,
                                &Message::Clipboard {
                                    id: 0,
                                    seq_num: 0,
                                    mark: 0,
                                    data,
                                },
                            )
                            .await?;
                        }
                    }
                } else if let Some(text) = &snapshot.text {
                    let data = il_proto::clipboard::encode_text(text, false);
                    if within_limit(&data) {
                        send(
                            &mut writer,
                            &Message::Clipboard {
                                id: 0,
                                seq_num: 0,
                                mark: 0,
                                data,
                            },
                        )
                        .await?;
                    }
                }
            }
        }
    }
}
fn zip_options() -> zip::write::SimpleFileOptions {
    zip::write::SimpleFileOptions::default().compression_method(zip::CompressionMethod::Deflated)
}

fn create_zip(source: &Path, target: &Path) -> Result<()> {
    let mut total: u64 = 0;
    collect_size(source, &mut total)?;
    if total > MAXIMUM_TRANSFER_SIZE {
        return Err(anyhow!("directory exceeds 256 MiB"));
    }
    if let Some(parent) = target.parent() {
        std::fs::create_dir_all(parent)?;
    }
    let file = std::fs::File::create(target)?;
    let mut writer = zip::ZipWriter::new(file);
    let parent = source.parent().unwrap_or(source);
    if let Ok(relative) = source.strip_prefix(parent) {
        let name = relative.to_string_lossy().replace('\\', "/");
        if !name.is_empty() {
            writer.add_directory(format!("{name}/"), zip_options())?;
        }
    }
    for entry in walk(source) {
        let metadata = std::fs::symlink_metadata(&entry)?;
        let relative = entry.strip_prefix(parent)?;
        let name = relative.to_string_lossy().replace('\\', "/");
        if metadata.is_dir() {
            writer.add_directory(format!("{name}/"), zip_options())?;
        } else if metadata.is_file() {
            writer.start_file(name, zip_options())?;
            let mut input = std::fs::File::open(&entry)?;
            std::io::copy(&mut input, &mut writer)?;
        }
    }
    writer.finish()?;
    Ok(())
}

fn collect_size(path: &Path, total: &mut u64) -> Result<()> {
    let metadata = std::fs::symlink_metadata(path)?;
    if metadata.is_file() {
        *total = total.saturating_add(metadata.len());
        if *total > MAXIMUM_TRANSFER_SIZE {
            return Err(anyhow!("directory exceeds 256 MiB"));
        }
    } else if metadata.is_dir() {
        for entry in std::fs::read_dir(path)? {
            collect_size(&entry?.path(), total)?;
        }
    }
    Ok(())
}

fn walk(path: &Path) -> Vec<PathBuf> {
    let mut entries = Vec::new();
    if let Ok(read) = std::fs::read_dir(path) {
        for entry in read.flatten() {
            let entry_path = entry.path();
            let Ok(metadata) = std::fs::symlink_metadata(&entry_path) else {
                continue;
            };
            if metadata.file_type().is_symlink() {
                continue;
            }
            entries.push(entry_path.clone());
            if metadata.is_dir() {
                entries.extend(walk(&entry_path));
            }
        }
    }
    entries
}

fn extract_zip(archive: &Path, destination: &Path, expected: &str) -> Result<PathBuf> {
    let file = std::fs::File::open(archive)?;
    let mut zip = zip::ZipArchive::new(file)?;
    std::fs::create_dir_all(destination)?;
    let root = destination.join(expected);
    let mut total: u64 = 0;
    for index in 0..zip.len() {
        let mut entry = zip.by_index(index)?;
        let Some(enclosed) = entry.enclosed_name() else {
            return Err(anyhow!("unsafe zip entry"));
        };
        let relative = enclosed.strip_prefix(expected).unwrap_or(&enclosed);
        let target = root.join(relative);
        if entry.is_dir() {
            std::fs::create_dir_all(&target)?;
            continue;
        }
        total = total.saturating_add(entry.size());
        if total > MAXIMUM_TRANSFER_SIZE {
            return Err(anyhow!("archive exceeds 256 MiB"));
        }
        if let Some(parent) = target.parent() {
            std::fs::create_dir_all(parent)?;
        }
        let mut output = std::fs::File::create(&target)?;
        std::io::copy(&mut entry, &mut output)?;
    }
    Ok(root)
}

pub async fn run_client(
    settings: Settings,
    mut events: broadcast::Receiver<ReceivedFile>,
) -> Result<()> {
    loop {
        let result = connect_once(&settings, &mut events).await;
        secure::send(&Message::Leave);
        match result {
            Ok(()) => log("client: session ended"),
            Err(error) => {
                log(&format!("client: {error:#}"));
                ipc::error(format!("{error:#}"));
            }
        }
        tokio::time::sleep(Duration::from_secs(1)).await;
    }
}
