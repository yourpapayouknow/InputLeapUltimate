// 每份 offer 使用独立的本机命名管道，索引到 UUID 的映射只保留在代理中。
use anyhow::{ensure, Context, Result};
use il_proto::{FileClipboardItemKind, FileClipboardOffer};
use std::collections::HashSet;
use std::os::windows::ffi::OsStrExt;
use std::os::windows::io::AsRawHandle;
use std::path::PathBuf;
use std::process::{Child, Command};
use std::sync::atomic::{AtomicU32, Ordering};
use std::time::Duration;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::windows::named_pipe::{NamedPipeServer, ServerOptions};
use tokio::sync::{mpsc, oneshot};
use tokio::time::timeout;
use uuid::Uuid;
use windows_sys::Win32::System::DataExchange::GetClipboardOwner;
use windows_sys::Win32::System::Pipes::GetNamedPipeClientProcessId;
use windows_sys::Win32::System::Registry::{RegGetValueW, HKEY_CURRENT_USER, RRF_RT_REG_DWORD};
use windows_sys::Win32::UI::WindowsAndMessaging::GetWindowThreadProcessId;

static HOST_PID: AtomicU32 = AtomicU32::new(0);
pub const LIFETIME: Duration = Duration::from_secs(90);

// 剪贴板序列号也会因延迟渲染而改变，按实际窗口所属进程防回播。
pub fn owns_clipboard() -> bool {
    let pid = HOST_PID.load(Ordering::Acquire);
    if pid == 0 {
        return false;
    }
    let mut owner = 0;
    unsafe { GetWindowThreadProcessId(GetClipboardOwner(), &mut owner) };
    pid == owner
}

// 旧应用兼容开关，下一份清单生效。
fn eager() -> bool {
    let mut enabled = 0u32;
    let mut size = 4;
    unsafe {
        RegGetValueW(
            HKEY_CURRENT_USER,
            windows_sys::w!("Software\\InputLeap"),
            windows_sys::w!("EagerFileClipboard"),
            RRF_RT_REG_DWORD,
            std::ptr::null_mut(),
            (&mut enabled as *mut u32).cast(),
            &mut size,
        ) == 0
            && enabled != 0
    }
}

// Windows 外壳拒绝末尾的句点和空格；仅处理接收端名称。
pub(crate) fn win_name(name: &str) -> &str {
    match name.trim_end_matches(['.', ' ']) {
        "" => "_",
        cleaned => cleaned,
    }
}

// 重名时在扩展名前添加序号，保留原有索引与 UUID。
fn unique_name(raw: &str, used: &mut HashSet<String>) -> String {
    let name = win_name(raw);
    let mut result = name.to_owned();
    let (stem, suffix) = match name.rfind('.') {
        Some(i) if i > 0 => name.split_at(i),
        _ => (name, ""),
    };
    let mut number = 2;
    while !used.insert(result.to_lowercase()) {
        result = format!("{stem} ({number}){suffix}");
        number += 1;
    }
    result
}

// 混合目录走已有 HDROP 路径。
fn manifest(offer: &FileClipboardOffer) -> Option<Vec<u8>> {
    if offer.items.is_empty() || offer.items.len() > il_proto::file_clipboard::MAXIMUM_ITEMS {
        return None;
    }
    let mut bytes = (offer.items.len() as u32).to_le_bytes().to_vec();
    let mut used = HashSet::new();
    for item in &offer.items {
        let name: Vec<_> = unique_name(&item.name, &mut used).encode_utf16().collect();
        if item.kind != FileClipboardItemKind::File || name.is_empty() || name.len() >= 260 {
            return None;
        }
        let time = item
            .modified_at_milliseconds
            .and_then(|ms| ms.checked_add(11_644_473_600_000))
            .and_then(|ms| u64::try_from(ms).ok())
            .and_then(|ms| ms.checked_mul(10_000))
            .unwrap_or(0);
        bytes.extend(item.size.to_le_bytes());
        bytes.extend(time.to_le_bytes());
        bytes.extend((name.len() as u32).to_le_bytes());
        bytes.extend(name.into_iter().flat_map(u16::to_le_bytes));
    }
    Some(bytes)
}

pub type Reply = oneshot::Sender<Option<PathBuf>>;

pub struct Pull {
    pub index: usize,
    pub reply: Reply,
}

pub struct Host {
    child: Child,
    task: tokio::task::JoinHandle<()>,
    pub pulls: mpsc::Receiver<Pull>,
    pub waiting: Option<(Uuid, Reply)>,
}

impl Host {
    // 宿主随代理继承 UI 的 Job，任务退出时也显式回收。
    pub fn start(offer: &FileClipboardOffer) -> Result<Option<Self>> {
        let Some(bytes) = manifest(offer) else {
            return Ok(None);
        };
        if eager() {
            return Ok(None);
        }
        let exe = std::env::current_exe()?.with_file_name("InputLeapFileHost.exe");
        let name = format!(r"\\.\pipe\InputLeapFileHost-{}", Uuid::new_v4());
        let pipe = ServerOptions::new()
            .first_pipe_instance(true)
            .reject_remote_clients(true)
            .create(&name)?;
        let started = std::time::Instant::now();
        let child = Command::new(exe).arg(name).spawn()?;
        let pid = child.id();
        HOST_PID.store(pid, Ordering::Release);
        let (tx, pulls) = mpsc::channel(1);
        let id = offer.id;
        let task = tokio::spawn(async move {
            if let Err(error) = serve(pipe, pid, bytes, tx, id, started).await {
                crate::log(&format!("filehost: {id} ended: {error:#}"));
            }
        });
        Ok(Some(Self {
            child,
            task,
            pulls,
            waiting: None,
        }))
    }

    // 只完成与当前请求匹配的条目，过期或重复的事件不影响下一项。
    pub fn finish(&mut self, item: Uuid, path: Option<PathBuf>) {
        if self.waiting.as_ref().is_some_and(|(id, _)| *id == item) {
            let (_, reply) = self.waiting.take().unwrap();
            if path.is_none() {
                crate::tray_notify("文件接收失败，请重试粘贴");
            }
            let _ = reply.send(path);
        }
    }
}

impl Drop for Host {
    // 断连、剪贴板覆盖及会话取消时解除所有等待。
    fn drop(&mut self) {
        self.task.abort();
        let _ = HOST_PID.compare_exchange(self.child.id(), 0, Ordering::AcqRel, Ordering::Acquire);
        let _ = self.child.kill();
        let _ = self.child.wait();
    }
}

// STA 每次只发出一个请求。等待 QUIC 时同时侦听管道断开。
async fn serve(
    mut pipe: NamedPipeServer,
    pid: u32,
    bytes: Vec<u8>,
    tx: mpsc::Sender<Pull>,
    id: Uuid,
    started: std::time::Instant,
) -> Result<()> {
    let init = async {
        pipe.connect().await?;
        let mut client = 0;
        ensure!(
            unsafe { GetNamedPipeClientProcessId(pipe.as_raw_handle(), &mut client) } != 0
                && client == pid,
            "unexpected pipe client"
        );
        pipe.write_all(&bytes).await?;
        ensure!(
            pipe.read_u32_le().await? == u32::MAX,
            "missing clipboard acknowledgement"
        );
        Ok::<_, anyhow::Error>(())
    };
    if let Err(error) = timeout(Duration::from_secs(5), init)
        .await
        .context("publish timeout")
        .and_then(|r| r)
    {
        crate::tray_notify("文件剪贴板发布失败，请重新复制");
        return Err(error);
    }
    crate::log(&format!(
        "filehost: published {id} in {} ms",
        started.elapsed().as_millis()
    ));
    loop {
        let index = pipe.read_u32_le().await? as usize;
        let (reply, answer) = oneshot::channel();
        if tx.send(Pull { index, reply }).await.is_err() {
            return Ok(());
        }
        let path = tokio::select! {
            result = answer => result?,
            _ = pipe.read_u8() => return Ok(()),
        };
        let units: Vec<u16> = path
            .as_deref()
            .map(|p| p.as_os_str().encode_wide().collect())
            .unwrap_or_default();
        let mut data = (units.len() as u32).to_le_bytes().to_vec();
        data.extend(units.into_iter().flat_map(u16::to_le_bytes));
        pipe.write_all(&data).await?;
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::session::{handle_received_file, handle_remote_offer, next_pull, remote_cancel};
    use crate::{quic, tls};
    use il_proto::{FileClipboardArchiveFormat, FileClipboardItem, FileClipboardMessage, Message};
    use std::collections::HashMap;

    // 包括空文件，25 项共约 21 MiB，与外部 OLE 探针一致。
    fn offer(count: usize) -> FileClipboardOffer {
        FileClipboardOffer::new(
            Uuid::new_v4(),
            (0..count)
                .map(|i| {
                    FileClipboardItem::new(
                        Uuid::new_v4(),
                        format!("测试{i}.{}", if i % 2 == 0 { "bin" } else { "txt" }),
                        FileClipboardItemKind::File,
                        (i * 73728) as u64,
                        Some(0),
                        None,
                    )
                    .unwrap()
                })
                .collect(),
        )
        .unwrap()
    }

    // 覆盖跨平台名称冲突、已有序号和没有扩展名的情况。
    #[test]
    fn windows_names() {
        let mut used = HashSet::new();
        for (raw, expected) in [
            ("file_1.", "file_1"),
            ("file_1 ", "file_1 (2)"),
            ("FILE_1", "FILE_1 (3)"),
            ("报告 (2).txt", "报告 (2).txt"),
            ("报告.txt", "报告.txt"),
            ("报告.txt.  .", "报告 (3).txt"),
            ("...", "_"),
            (".hidden", ".hidden"),
            (".hidden ", ".hidden (2)"),
        ] {
            assert_eq!(unique_name(raw, &mut used), expected);
        }
    }

    #[test]
    fn descriptor_boundaries() {
        let mut files = offer(1);
        let item = &mut files.items[0];
        item.name = "a".repeat(259);
        item.size = 0;
        let bytes = manifest(&files).unwrap();
        assert_eq!(&bytes[4..12], &[0; 8]);
        assert_eq!(&bytes[12..20], &116444736000000000u64.to_le_bytes());
        assert_eq!(&bytes[20..24], &259u32.to_le_bytes());
        files.items[0].name.push('b');
        assert!(manifest(&files).is_none());
        files.items.clear();
        assert!(manifest(&files).is_none());
    }

    #[tokio::test]
    async fn mixed_fallback() {
        // 测试清单不能混入真实代理的传输日志。
        crate::logging::configure("Info", false, "");
        let mut files = offer(2);
        files.items[1].kind = FileClipboardItemKind::Directory;
        files.items[1].archive_format = Some(FileClipboardArchiveFormat::Zip);
        assert!(manifest(&files).is_none());
        let mut incoming = HashMap::new();
        let mut writer = Vec::new();
        let dir = std::env::temp_dir();
        handle_remote_offer(files.clone(), false, None, &dir, &mut writer, &mut incoming)
            .await
            .unwrap();
        assert!(writer.is_empty() && incoming.is_empty());
        handle_remote_offer(files.clone(), true, None, &dir, &mut writer, &mut incoming)
            .await
            .unwrap();
        assert_eq!(incoming[&files.id].pending.len(), 2);
        assert!(!writer.is_empty());
        tokio::fs::remove_dir(dir.join(files.id.to_string()))
            .await
            .unwrap();
    }

    // 等待新宿主获得剪贴板。
    async fn wait_owner() -> Result<()> {
        timeout(Duration::from_secs(3), async {
            while !owns_clipboard() {
                tokio::time::sleep(Duration::from_millis(2)).await;
            }
        })
        .await
        .context("filehost ownership")
    }

    // 检查取消消息包含正确的清单和全部未取条目。
    fn check_cancel(action: Option<Message>, files: &FileClipboardOffer) -> Result<()> {
        let Some(Message::FileClipboard { data }) = action else {
            anyhow::bail!("missing cancel")
        };
        let FileClipboardMessage::Cancel(cancel) = FileClipboardMessage::decode(&data)? else {
            anyhow::bail!("wrong action")
        };
        ensure!(cancel.offer_id == files.id);
        ensure!(cancel
            .item_ids
            .iter()
            .copied()
            .eq(files.items.iter().map(|item| item.id)));
        Ok(())
    }

    // 只在非交互测试会话显式执行；真实 COM、管道、请求编码及 QUIC 回环。
    #[tokio::test]
    #[ignore = "run win32/tools/test-filehost.ps1 in an isolated Windows session"]
    async fn ole_roundtrip() -> Result<()> {
        ensure!(std::env::var("IL_TEST_ISOLATED").as_deref() == Ok("1"));
        crate::logging::configure("Info", false, "");
        let files = offer(25);
        let peer = Some(Uuid::new_v4());
        let mut incoming = HashMap::new();
        let mut writer = Vec::new();
        let dir = std::env::temp_dir().join(Uuid::new_v4().to_string());
        tokio::fs::create_dir(&dir).await?;
        let pem = PathBuf::from(std::env::var_os("IL_TEST_PEM").context("missing test identity")?);
        let (events, mut received) = tokio::sync::broadcast::channel(16);
        let identity = tls::load_identity(&pem)?;
        let trusted = vec![identity.fingerprint];
        let (address, _accept_loop) = quic::listen_at(
            identity,
            trusted.clone(),
            dir.join("received"),
            events,
            "127.0.0.1:0".parse()?,
        )?;
        let started = std::time::Instant::now();
        handle_remote_offer(files.clone(), true, peer, &dir, &mut writer, &mut incoming).await?;
        ensure!(writer.is_empty() && incoming[&files.id].pending.is_empty());
        wait_owner().await?;
        let latency = started.elapsed();
        println!("25 descriptors, owner after {latency:?}");
        let probe = std::env::current_exe()?.with_file_name("InputLeapClipboardProbe.exe");
        let mut child = Command::new(&probe).spawn()?;
        let mut requests = 0;
        let mut hits = 0;
        let limit = tokio::time::Instant::now() + Duration::from_secs(60);
        loop {
            tokio::select! {
                _ = tokio::time::sleep_until(limit) => {
                    let _ = child.kill();
                    anyhow::bail!("probe stalled after {requests} requests, {hits} cached");
                }
                _ = tokio::time::sleep(Duration::from_millis(10)) => {
                    if let Some(status) = child.try_wait()? {
                        ensure!(status.success(), "probe exited {status}, requests={requests}, cached={hits}");
                        break;
                    }
                }
                (source, message) = next_pull(&mut incoming) => {
                    ensure!(source == peer && !incoming.is_empty(), "owner lost");
                    let Some(Message::FileClipboard { data }) = message else {
                        hits += 1;
                        continue;
                    };
                    let FileClipboardMessage::Request(request) = FileClipboardMessage::decode(&data)? else {
                        anyhow::bail!("unexpected cancel");
                    };
                    ensure!(request.offer_id == files.id && request.item_ids.len() == 1);
                    requests += 1;
                    if requests == 1 {
                        println!("25 descriptors validated and first pull after {:?}", started.elapsed());
                        ensure!(started.elapsed() <= Duration::from_millis(300), "descriptor latency");
                        ensure!(request.item_ids[0] == files.items[0].id);
                        remote_cancel(request, &mut incoming)?;
                        continue;
                    }
                    let index = 26 - requests;
                    let item = &files.items[index];
                    ensure!(request.item_ids[0] == item.id);
                    let path = dir.join(&item.name);
                    tokio::fs::write(&path, vec![index as u8; item.size as usize]).await?;
                    quic::send_to(tls::load_identity(&pem)?, trusted.clone(), path, address, Some(item.id)).await?;
                    let event = timeout(Duration::from_secs(3), received.recv()).await??;
                    ensure!(event.transfer_id == Some(item.id));
                    handle_received_file(event, &mut incoming).await?;
                }
            }
        }
        ensure!(requests == 26 && hits == 25 && incoming[&files.id].ready.len() == 25);
        println!("requests={requests}, hits={hits}, 25 QUIC acknowledgements, one cancellation then successful retry");
        crate::clipboard::write_text("replacement")?;
        let (_, action) = timeout(Duration::from_secs(2), next_pull(&mut incoming)).await?;
        ensure!(action.is_none() && incoming.is_empty() && !owns_clipboard());
        handle_remote_offer(files.clone(), true, peer, &dir, &mut writer, &mut incoming).await?;
        // 在第一项取流等待 QUIC 时覆盖剪贴板，所有未就绪条目必须取消。
        wait_owner().await?;
        let mut interrupted = Command::new(&probe).arg("--interrupt").spawn()?;
        let (_, pull) = timeout(Duration::from_secs(3), next_pull(&mut incoming)).await?;
        ensure!(pull.is_some() && incoming[&files.id].pending.len() == 1);
        crate::clipboard::write_text("interrupt")?;
        let (_, action) = timeout(Duration::from_secs(3), next_pull(&mut incoming)).await?;
        check_cancel(action, &files)?;
        ensure!(incoming.is_empty());
        ensure!(interrupted.wait()?.success() && !owns_clipboard());
        println!("clipboard takeover cancelled 25 outstanding items");
        handle_remote_offer(files.clone(), true, peer, &dir, &mut writer, &mut incoming).await?;
        incoming.get_mut(&files.id).unwrap().created_at -= LIFETIME;
        let (_, action) = timeout(Duration::from_secs(2), next_pull(&mut incoming)).await?;
        check_cancel(action, &files)?;
        ensure!(incoming.is_empty());
        tokio::fs::remove_dir_all(dir).await?;
        Ok(())
    }
}
