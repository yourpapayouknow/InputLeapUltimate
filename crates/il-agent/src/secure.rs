use anyhow::{anyhow, Context, Result};
use il_proto::{Message, PacketStreamFilter};
use std::ffi::OsStr;
use std::io::Write;
use std::os::windows::ffi::OsStrExt;
use std::ptr::null_mut;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, OnceLock};
use std::time::Duration;
use tokio::io::AsyncWriteExt;
use tokio::sync::mpsc::{unbounded_channel, UnboundedSender};

pub const PIPE_NAME: &str = r"\\.\pipe\InputLeapSecure";

static SENDER: OnceLock<Mutex<Option<UnboundedSender<Vec<u8>>>>> = OnceLock::new();
static CONNECTED: AtomicBool = AtomicBool::new(false);

fn log(message: &str) {
    crate::log(message);
}

fn worker_log(message: &str) {
    let base = std::env::var("ProgramData").unwrap_or_else(|_| "C:\\ProgramData".into());
    let directory = std::path::PathBuf::from(base).join("InputLeap");
    let _ = std::fs::create_dir_all(&directory);
    if let Ok(mut file) = std::fs::OpenOptions::new()
        .create(true)
        .append(true)
        .open(directory.join("secure.log"))
    {
        let _ = writeln!(file, "{message}");
    }
}

fn wide(value: &str) -> Vec<u16> {
    OsStr::new(value).encode_wide().chain(Some(0)).collect()
}

pub fn start(runtime: &tokio::runtime::Runtime) {
    let (sender, mut receiver) = unbounded_channel::<Vec<u8>>();
    let _ = SENDER.set(Mutex::new(Some(sender)));
    runtime.spawn(async move {
        loop {
            match tokio::net::windows::named_pipe::ClientOptions::new().open(PIPE_NAME) {
                Ok(mut pipe) => {
                    CONNECTED.store(true, Ordering::SeqCst);
                    log("secure: worker connected");
                    let heartbeat = Message::NoOp.encode_framed();
                    let mut tick = tokio::time::interval(Duration::from_millis(300));
                    loop {
                        let frame = tokio::select! {
                            frame = receiver.recv() => match frame {
                                Some(frame) => frame,
                                None => return,
                            },
                            _ = tick.tick() => heartbeat.clone(),
                        };
                        if let Err(error) = pipe.write_all(&frame).await {
                            CONNECTED.store(false, Ordering::SeqCst);
                            log(&format!("secure: write failed: {error}"));
                            break;
                        }
                    }
                }
                Err(_) => {
                    CONNECTED.store(false, Ordering::SeqCst);
                    tokio::time::sleep(Duration::from_secs(1)).await;
                }
            }
        }
    });
}

pub fn send_test_escape() -> Result<()> {
    let runtime = tokio::runtime::Builder::new_current_thread()
        .enable_all()
        .build()?;
    runtime.block_on(async {
        let mut pipe = tokio::net::windows::named_pipe::ClientOptions::new()
            .open(PIPE_NAME)
            .context("open secure worker pipe")?;
        for message in [
            Message::KeyDown {
                key: 0xEF1B,
                mask: 0,
                button: 0,
            },
            Message::KeyUp {
                key: 0xEF1B,
                mask: 0,
                button: 0,
            },
        ] {
            pipe.write_all(&message.encode_framed()).await?;
        }
        Ok::<(), anyhow::Error>(())
    })
}

pub fn is_connected() -> bool {
    CONNECTED.load(Ordering::SeqCst)
}

static LAST_DESKTOP: Mutex<Option<String>> = Mutex::new(None);

/* SYSTEM worker 跟随活动输入桌面（Default / Winlogon 安全桌面），并切到该桌面注入。 */
fn follow_input_desktop(injector: &mut crate::input::InputInjector) {
    use windows_sys::Win32::Foundation::{CloseHandle, GetLastError};
    use windows_sys::Win32::System::StationsAndDesktops::{OpenInputDesktop, SetThreadDesktop};
    unsafe {
        let desktop = OpenInputDesktop(0, 0, 0x01FF);
        if desktop.is_null() {
            return;
        }
        let mut buffer = [0u16; 128];
        let mut needed = 0u32;
        let mut name = String::new();
        let ok = windows_sys::Win32::System::StationsAndDesktops::GetUserObjectInformationW(
            desktop,
            2,
            buffer.as_mut_ptr() as *mut _,
            (buffer.len() * 2) as u32,
            &mut needed,
        );
        if ok != 0 {
            let length = buffer.iter().position(|value| *value == 0).unwrap_or(0);
            name = String::from_utf16_lossy(&buffer[..length]);
        }
        let mut last = LAST_DESKTOP.lock().unwrap();
        if last.as_deref() == Some(name.as_str()) {
            CloseHandle(desktop);
            return;
        }
        if SetThreadDesktop(desktop) != 0 {
            worker_log(&format!("worker desktop -> {name}"));
            *last = Some(name);
            injector.release_all();
            injector.refresh_display();
        } else {
            let error = GetLastError();
            worker_log(&format!("worker desktop switch failed ({name}): {error}"));
            CloseHandle(desktop);
        }
    }
}

pub fn send(message: &Message) {
    if !CONNECTED.load(Ordering::SeqCst) {
        return;
    }
    let Some(sender) = SENDER.get() else { return };
    let frame = message.encode_framed();
    if let Some(sender) = sender.lock().unwrap().as_ref() {
        let _ = sender.send(frame);
    }
}

/* 从 source.txt 指向的应用目录比对版本；不同则自我替换并退出，服务自动拉起新 worker。 */
fn maybe_self_update() {
    let base = std::env::var("ProgramData").unwrap_or_else(|_| "C:\\ProgramData".into());
    let directory = std::path::PathBuf::from(base).join("InputLeap").join("service");
    let Ok(source_text) = std::fs::read_to_string(directory.join("source.txt")) else {
        return;
    };
    let source = std::path::PathBuf::from(source_text.trim());
    if source.as_os_str().is_empty() {
        return;
    }
    let Ok(current) = std::env::current_exe() else { return };
    if current == source {
        return;
    }
    let (Ok(src), Ok(cur)) = (std::fs::metadata(&source), std::fs::metadata(&current)) else {
        return;
    };
    let newer = match (src.modified().ok(), cur.modified().ok()) {
        (Some(source_time), Some(current_time)) => source_time > current_time,
        _ => false,
    };
    if src.len() == cur.len() && !newer {
        return;
    }
    let backup = current.with_extension("old.exe");
    let _ = std::fs::remove_file(&backup);
    if std::fs::rename(&current, &backup).is_err() {
        worker_log("self-update: rename failed");
        return;
    }
    match std::fs::copy(&source, &current) {
        Ok(_) => {
            worker_log("worker self-updated, exiting for restart");
            std::process::exit(0);
        }
        Err(error) => {
            let _ = std::fs::rename(&backup, &current);
            worker_log(&format!("self-update: copy failed: {error}"));
        }
    }
}

pub fn run_worker(pipe_name: &str, sid: &str) -> Result<()> {
    let mutex_name = wide("Local\\InputLeapSecureWorker");
    let mutex = unsafe {
        windows_sys::Win32::System::Threading::CreateMutexW(
            std::ptr::null(),
            0,
            mutex_name.as_ptr(),
        )
    };
    if mutex.is_null() {
        return Err(anyhow!("secure worker mutex"));
    }
    if unsafe { windows_sys::Win32::Foundation::GetLastError() }
        == windows_sys::Win32::Foundation::ERROR_ALREADY_EXISTS
    {
        return Ok(());
    }
    let desktop_name = unsafe {
        let desktop = windows_sys::Win32::System::StationsAndDesktops::GetThreadDesktop(
            windows_sys::Win32::System::Threading::GetCurrentThreadId(),
        );
        let mut buffer = [0u16; 128];
        let mut needed = 0u32;
        let ok = windows_sys::Win32::System::StationsAndDesktops::GetUserObjectInformationW(
            desktop,
            2,
            buffer.as_mut_ptr() as *mut _,
            (buffer.len() * 2) as u32,
            &mut needed,
        );
        if ok != 0 {
            let length = buffer.iter().position(|value| *value == 0).unwrap_or(0);
            String::from_utf16_lossy(&buffer[..length])
        } else {
            "unknown".into()
        }
    };
    worker_log(&format!("worker start desktop={desktop_name}"));
    maybe_self_update();
    let mut injector = crate::input::InputInjector::new();
    let sddl = format!(
        "D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;{})S:(ML;;NW;;;ME)",
        if sid.is_empty() { "IU" } else { sid }
    );
    let sddl_wide = wide(&sddl);
    let mut descriptor = null_mut();
    let converted = unsafe {
        windows_sys::Win32::Security::Authorization::ConvertStringSecurityDescriptorToSecurityDescriptorW(
            sddl_wide.as_ptr(),
            1,
            &mut descriptor,
            null_mut(),
        )
    };
    if converted == 0 {
        return Err(anyhow!("secure worker security descriptor"));
    }
    let attributes = windows_sys::Win32::Security::SECURITY_ATTRIBUTES {
        nLength: std::mem::size_of::<windows_sys::Win32::Security::SECURITY_ATTRIBUTES>() as u32,
        lpSecurityDescriptor: descriptor,
        bInheritHandle: 0,
    };
    let pipe_wide = wide(pipe_name);
    loop {
        let flags = windows_sys::Win32::Storage::FileSystem::PIPE_ACCESS_DUPLEX;
        let handle = unsafe {
            windows_sys::Win32::System::Pipes::CreateNamedPipeW(
                pipe_wide.as_ptr(),
                flags,
                windows_sys::Win32::System::Pipes::PIPE_TYPE_BYTE
                    | windows_sys::Win32::System::Pipes::PIPE_READMODE_BYTE
                    | windows_sys::Win32::System::Pipes::PIPE_WAIT
                    | windows_sys::Win32::System::Pipes::PIPE_REJECT_REMOTE_CLIENTS,
                255,
                65536,
                65536,
                0,
                &attributes,
            )
        };
        if handle == windows_sys::Win32::Foundation::INVALID_HANDLE_VALUE {
            worker_log(&format!("worker pipe create failed: {}", unsafe {
                windows_sys::Win32::Foundation::GetLastError()
            }));
            std::thread::sleep(Duration::from_secs(1));
            continue;
        }
        let connected =
            unsafe { windows_sys::Win32::System::Pipes::ConnectNamedPipe(handle, null_mut()) };
        if connected == 0 {
            let error = unsafe { windows_sys::Win32::Foundation::GetLastError() };
            if error != 535 {
                unsafe { windows_sys::Win32::Foundation::CloseHandle(handle) };
                worker_log(&format!("worker connect failed: {error}"));
                continue;
            }
        }
        worker_log("worker client connected");
        let mut filter = PacketStreamFilter::new();
        let mut buffer = [0u8; 8192];
        let mut first_input = true;
        let mut last_desktop_check = std::time::Instant::now() - Duration::from_secs(1);
        let mut last_update_check = std::time::Instant::now();
        loop {
            let mut read = 0u32;
            let ok = unsafe {
                windows_sys::Win32::Storage::FileSystem::ReadFile(
                    handle,
                    buffer.as_mut_ptr(),
                    buffer.len() as u32,
                    &mut read,
                    null_mut(),
                )
            };
            if ok == 0 || read == 0 {
                break;
            }
            filter.append(&buffer[..read as usize]);
            let mut frame_error = false;
            loop {
                let payload = match filter.pop_next_packet() {
                    Ok(Some(payload)) => payload,
                    Ok(None) => break,
                    Err(_) => {
                        worker_log("worker frame error");
                        frame_error = true;
                        break;
                    }
                };
                if let Ok(message) = Message::decode(&payload) {
                    if first_input && !matches!(message, Message::NoOp) {
                        first_input = false;
                        worker_log("worker first input");
                    }
                    if last_update_check.elapsed() > Duration::from_secs(60) {
                        last_update_check = std::time::Instant::now();
                        maybe_self_update();
                    }
                    if last_desktop_check.elapsed() > Duration::from_millis(50) {
                        last_desktop_check = std::time::Instant::now();
                        follow_input_desktop(&mut injector);
                    }
                    injector.apply(&message);
                    if crate::input::take_send_failures() > 0 {
                        /* 注入被拒（桌面切换瞬间等）→ 立即重跟桌面并重试一次，不再静默丢弃。 */
                        follow_input_desktop(&mut injector);
                        injector.apply(&message);
                        worker_log("worker retried after SendInput failure");
                    }
                }
            }
            if frame_error {
                break;
            }
        }
        injector.release_all();
        unsafe { windows_sys::Win32::Foundation::CloseHandle(handle) };
        worker_log("worker client disconnected");
    }
}
