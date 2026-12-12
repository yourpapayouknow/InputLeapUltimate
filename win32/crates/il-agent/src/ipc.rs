use anyhow::{anyhow, Context, Result};
use serde::Serialize;
use serde_json::{json, Value};
use std::ffi::OsStr;
use std::io::ErrorKind;
use std::mem::size_of;
use std::os::windows::ffi::OsStrExt;
use std::path::PathBuf;
use std::ptr::null_mut;
use std::sync::{Mutex, OnceLock};
use std::time::Duration;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::windows::named_pipe::{NamedPipeServer, ServerOptions};
use tokio::sync::watch;

use crate::settings::{self, Settings};

pub const PIPE_NAME: &str = r"\\.\pipe\InputLeapAgent";
const MAXIMUM_REQUEST: usize = 1024 * 1024;

#[derive(Debug, Clone, Serialize)]
pub struct Status {
    pub role: String,
    pub elevated: bool,
    pub connected: bool,
    pub ready: bool,
    pub clients: usize,
    pub enabled: bool,
    pub host: String,
    pub name: String,
    pub clipboard: bool,
    pub files: bool,
    pub last_error: Option<String>,
    pub version: String,
}

static STATUS: Mutex<Status> = Mutex::new(Status {
    role: String::new(),
    elevated: false,
    connected: false,
    ready: false,
    clients: 0,
    enabled: true,
    host: String::new(),
    name: String::new(),
    clipboard: true,
    files: true,
    last_error: None,
    version: String::new(),
});

static RESTART: OnceLock<watch::Sender<u64>> = OnceLock::new();

pub fn set_restart_sender(sender: watch::Sender<u64>) {
    let _ = RESTART.set(sender);
}

pub fn request_restart() {
    if let Some(sender) = RESTART.get() {
        let next = sender.borrow().wrapping_add(1);
        let _ = sender.send(next);
        log("ipc: restart requested");
    } else {
        log("ipc: restart requested before supervisor ready");
    }
}

pub fn init(settings: &Settings, role: &str, elevated: bool) {
    let mut status = STATUS.lock().unwrap();
    status.role = role.to_string();
    status.elevated = elevated;
    status.enabled = settings.enabled;
    status.host = settings.server_host.clone();
    status.name = settings.screen_name();
    status.clipboard = settings.clipboard_sharing_enabled;
    status.files = settings.file_transfer_enabled;
    status.connected = false;
    status.ready = false;
    status.clients = 0;
    status.version = env!("CARGO_PKG_VERSION").to_string();
}

pub fn client_state(connected: bool, ready: bool, error: Option<String>) {
    let mut status = STATUS.lock().unwrap();
    status.connected = connected;
    status.ready = ready;
    status.last_error = error;
}

pub fn error(message: String) {
    let mut status = STATUS.lock().unwrap();
    status.connected = false;
    status.ready = false;
    status.last_error = Some(message);
}

pub fn clear_error() {
    STATUS.lock().unwrap().last_error = None;
}

pub fn server_state(clients: usize, ready: usize) {
    let mut status = STATUS.lock().unwrap();
    status.clients = clients;
    status.connected = clients > 0;
    status.ready = ready > 0;
    if ready > 0 {
        status.last_error = None;
    }
}

pub fn snapshot() -> Status {
    STATUS.lock().unwrap().clone()
}

pub async fn serve() -> Result<()> {
    let mut server = loop {
        match first_pipe() {
            Ok(server) => break server,
            Err(error) => {
                log(&format!("ipc: listener create failed: {error:#}"));
                tokio::time::sleep(Duration::from_secs(1)).await;
            }
        }
    };
    loop {
        if let Err(error) = server.connect().await {
            log(&format!("ipc: connect failed: {error}"));
            tokio::time::sleep(Duration::from_millis(500)).await;
            server = create_pipe(false)?;
            continue;
        }
        let connected = server;
        server = match create_pipe(false) {
            Ok(next) => next,
            Err(error) => {
                log(&format!("ipc: create next instance failed: {error}"));
                tokio::time::sleep(Duration::from_millis(500)).await;
                create_pipe(false)?
            }
        };
        tokio::spawn(async move {
            if let Err(error) = handle_client(connected).await {
                log(&format!("ipc: client failed: {error:#}"));
            }
        });
    }
}

fn first_pipe() -> Result<NamedPipeServer> {
    create_pipe(false)
}

fn current_user_sid() -> Option<String> {
    use windows_sys::Win32::Foundation::CloseHandle;
    use windows_sys::Win32::Security::Authorization::ConvertSidToStringSidW;
    use windows_sys::Win32::Security::{GetTokenInformation, TokenUser, TOKEN_QUERY, TOKEN_USER};
    use windows_sys::Win32::System::Threading::{GetCurrentProcess, OpenProcessToken};
    unsafe {
        let mut token = null_mut();
        if OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token) == 0 {
            return None;
        }
        let mut size = 0u32;
        GetTokenInformation(token, TokenUser, null_mut(), 0, &mut size);
        let mut buffer = vec![0u8; size as usize];
        let ok = GetTokenInformation(
            token,
            TokenUser,
            buffer.as_mut_ptr() as *mut _,
            size,
            &mut size,
        );
        if ok == 0 {
            CloseHandle(token);
            return None;
        }
        let user = &*(buffer.as_ptr() as *const TOKEN_USER);
        let mut string_ptr = null_mut();
        let converted = ConvertSidToStringSidW(user.User.Sid, &mut string_ptr);
        CloseHandle(token);
        if converted == 0 || string_ptr.is_null() {
            return None;
        }
        let mut length = 0usize;
        while *string_ptr.add(length) != 0 {
            length += 1;
        }
        let slice = std::slice::from_raw_parts(string_ptr, length);
        let value = String::from_utf16_lossy(slice);
        windows_sys::Win32::Foundation::LocalFree(string_ptr as *mut _);
        Some(value)
    }
}

fn create_pipe(first: bool) -> Result<NamedPipeServer> {
    use windows_sys::Win32::Foundation::LocalFree;
    use windows_sys::Win32::Security::Authorization::ConvertStringSecurityDescriptorToSecurityDescriptorW;
    use windows_sys::Win32::Security::SECURITY_ATTRIBUTES;
    let user = current_user_sid().unwrap_or_else(|| "IU".to_string());
    let sddl_text = format!("D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;{user})S:(ML;;NW;;;ME)");
    let sddl: Vec<u16> = OsStr::new(&sddl_text)
        .encode_wide()
        .chain(Some(0))
        .collect();
    let mut descriptor = null_mut();
    let converted = unsafe {
        ConvertStringSecurityDescriptorToSecurityDescriptorW(
            sddl.as_ptr(),
            1,
            &mut descriptor,
            null_mut(),
        )
    };
    if converted == 0 {
        return Err(anyhow!("build pipe security descriptor"));
    }
    let mut attributes = SECURITY_ATTRIBUTES {
        nLength: size_of::<SECURITY_ATTRIBUTES>() as u32,
        lpSecurityDescriptor: descriptor,
        bInheritHandle: 0,
    };
    let result = unsafe {
        ServerOptions::new()
            .first_pipe_instance(first)
            .create_with_security_attributes_raw(PIPE_NAME, &mut attributes as *mut _ as *mut _)
    };
    unsafe {
        LocalFree(descriptor as *mut _);
    }
    result.context("create agent pipe")
}

fn log(message: &str) {
    crate::log(message);
}

async fn handle_client(mut pipe: NamedPipeServer) -> Result<()> {
    let mut buffer = Vec::new();
    let mut chunk = [0u8; 4096];
    loop {
        let count = match pipe.read(&mut chunk).await {
            Ok(0) => return Ok(()),
            Ok(count) => count,
            Err(error) if error.kind() == ErrorKind::BrokenPipe => return Ok(()),
            Err(error) => return Err(error.into()),
        };
        buffer.extend_from_slice(&chunk[..count]);
        if buffer.len() > MAXIMUM_REQUEST {
            return Err(anyhow!("IPC request too large"));
        }
        while let Some(position) = buffer.iter().position(|value| *value == b'\n') {
            let line: Vec<u8> = buffer.drain(..=position).collect();
            let line = String::from_utf8_lossy(&line[..line.len().saturating_sub(1)])
                .trim()
                .to_string();
            if line.is_empty() {
                continue;
            }
            let request: Value = match serde_json::from_str(&line) {
                Ok(value) => value,
                Err(error) => {
                    write_response(&mut pipe, json!({"ok": false, "error": error.to_string()}))
                        .await?;
                    continue;
                }
            };
            let response = dispatch(request).await;
            write_response(&mut pipe, response).await?;
        }
    }
}

async fn write_response(pipe: &mut NamedPipeServer, response: Value) -> Result<()> {
    let mut data = serde_json::to_vec(&response)?;
    data.push(b'\n');
    pipe.write_all(&data).await?;
    pipe.flush().await?;
    Ok(())
}

fn ssl_directory() -> PathBuf {
    settings::settings_path()
        .parent()
        .map(|parent| parent.join("SSL"))
        .unwrap_or_else(|| PathBuf::from("SSL"))
}

fn status_fingerprint(client: bool) -> String {
    static SERVER: std::sync::OnceLock<String> = std::sync::OnceLock::new();
    static CLIENT: std::sync::OnceLock<String> = std::sync::OnceLock::new();
    let cached = if client { &CLIENT } else { &SERVER };
    cached
        .get_or_init(|| {
            let ssl = ssl_directory();
            if client {
                if let Ok(values) = crate::tls::read_fingerprints(
                    &ssl.join("Fingerprints").join("TrustedServers.txt"),
                ) {
                    if let Some(first) = values.first() {
                        return hex::encode(first);
                    }
                }
                return String::new();
            }
            match crate::tls::load_identity(&ssl.join("InputLeap.pem")) {
                Ok(identity) => hex::encode(identity.fingerprint),
                Err(_) => String::new(),
            }
        })
        .clone()
}

fn local_ipv4_addresses() -> String {
    use std::ffi::c_void;
    use std::net::Ipv4Addr;
    use windows_sys::Win32::NetworkManagement::IpHelper::{
        GetAdaptersAddresses, IP_ADAPTER_ADDRESSES_LH,
    };
    use windows_sys::Win32::NetworkManagement::Ndis::IfOperStatusUp;
    use windows_sys::Win32::Networking::WinSock::{AF_INET, SOCKADDR_IN};

    const ERROR_BUFFER_OVERFLOW: u32 = 111;
    const SKIP_FLAGS: u32 = 0x2 | 0x4 | 0x8 | 0x20;

    let mut size: u32 = 16 * 1024;
    let mut buffer: Vec<u64> = vec![0; size as usize / 8 + 1];
    let mut result = unsafe {
        GetAdaptersAddresses(
            AF_INET as u32,
            SKIP_FLAGS,
            std::ptr::null::<c_void>(),
            buffer.as_mut_ptr() as *mut IP_ADAPTER_ADDRESSES_LH,
            &mut size,
        )
    };
    if result == ERROR_BUFFER_OVERFLOW {
        buffer = vec![0; size as usize / 8 + 1];
        result = unsafe {
            GetAdaptersAddresses(
                AF_INET as u32,
                SKIP_FLAGS,
                std::ptr::null::<c_void>(),
                buffer.as_mut_ptr() as *mut IP_ADAPTER_ADDRESSES_LH,
                &mut size,
            )
        };
    }
    if result != 0 {
        return String::new();
    }

    let mut addresses: Vec<String> = Vec::new();
    unsafe {
        let mut adapter = buffer.as_mut_ptr() as *mut IP_ADAPTER_ADDRESSES_LH;
        while !adapter.is_null() {
            let entry = &*adapter;
            if entry.OperStatus == IfOperStatusUp {
                let mut unicast = entry.FirstUnicastAddress;
                while !unicast.is_null() {
                    let socket_address = (*unicast).Address;
                    if !socket_address.lpSockaddr.is_null()
                        && (*socket_address.lpSockaddr).sa_family == AF_INET
                    {
                        let sockaddr = &*(socket_address.lpSockaddr as *const SOCKADDR_IN);
                        let ip = Ipv4Addr::from(sockaddr.sin_addr.S_un.S_addr.to_ne_bytes());
                        if !ip.is_loopback() && !ip.is_link_local() {
                            let text = ip.to_string();
                            if !addresses.contains(&text) {
                                addresses.push(text);
                            }
                        }
                    }
                    unicast = (*unicast).Next;
                }
            }
            adapter = entry.Next;
        }
    }
    addresses.join(",")
}

async fn dispatch(request: Value) -> Value {
    let id = request.get("id").cloned();
    let command = request
        .get("command")
        .and_then(Value::as_str)
        .unwrap_or_default();
    match command {
        "status" => {
            let status = snapshot();
            json!({"id": id, "ok": true, "status": status})
        }
        "text_grid" => match settings::load_settings(&settings::settings_path()) {
            Ok(settings) => {
                let grid = settings.effective_grid();
                let text = grid
                    .iter()
                    .map(|row| {
                        row.iter()
                            .map(|cell| cell.clone().unwrap_or_default())
                            .collect::<Vec<_>>()
                            .join(";")
                    })
                    .collect::<Vec<_>>()
                    .join("|");
                json!({"id": id, "ok": true, "text": text})
            }
            Err(error) => json!({"id": id, "ok": false, "error": format!("{error:#}")}),
        },
        "text_status" => {
            let status = snapshot();
            let error = status
                .last_error
                .unwrap_or_default()
                .replace(['\r', '\n', ';'], " ");
            let bounds = crate::input::DesktopBounds::current();
            let mut cursor: windows_sys::Win32::Foundation::POINT =
                unsafe { std::mem::zeroed() };
            unsafe {
                windows_sys::Win32::UI::WindowsAndMessaging::GetCursorPos(&mut cursor);
            }
            let text = format!(
                "role={};connected={};ready={};enabled={};elevated={};clients={};host={};name={};clipboard={};files={};error={};ips={};fingerprint={};bounds={},{},{},{};cursor={},{}",
                status.role,
                status.connected as u8,
                status.ready as u8,
                status.enabled as u8,
                status.elevated as u8,
                status.clients,
                status.host,
                status.name,
                status.clipboard as u8,
                status.files as u8,
                error,
                local_ipv4_addresses(),
                status_fingerprint(status.role == "client"),
                bounds.x, bounds.y, bounds.width, bounds.height,
                cursor.x, cursor.y
            );
            json!({"id": id, "ok": true, "text": text})
        }
        "get_settings" => match read_settings() {
            Ok(settings) => json!({"id": id, "ok": true, "settings": settings}),
            Err(error) => json!({"id": id, "ok": false, "error": format!("{error:#}")}),
        },
        "save_settings" => match request.get("settings").cloned() {
            Some(value) => {
                let restart = request
                    .get("restart")
                    .and_then(Value::as_bool)
                    .unwrap_or(false);
                match save_settings(value, restart) {
                    Ok(restart) => json!({"id": id, "ok": true, "restart_required": restart}),
                    Err(error) => json!({"id": id, "ok": false, "error": format!("{error:#}")}),
                }
            }
            None => json!({"id": id, "ok": false, "error": "missing settings"}),
        },
        "set_fields" => match request.get("fields").and_then(Value::as_object) {
            Some(fields) => {
                let restart = request
                    .get("restart")
                    .and_then(Value::as_bool)
                    .unwrap_or(false);
                match set_fields(fields, restart) {
                    Ok(restart) => json!({"id": id, "ok": true, "restart_required": restart}),
                    Err(error) => json!({"id": id, "ok": false, "error": format!("{error:#}")}),
                }
            }
            None => json!({"id": id, "ok": false, "error": "missing fields"}),
        },
        "restart" => {
            request_restart();
            json!({"id": id, "ok": true, "restart_required": true})
        }
        "quit" => {
            crate::request_quit();
            json!({"id": id, "ok": true})
        }
        _ => json!({"id": id, "ok": false, "error": format!("unknown command: {command}")}),
    }
}

fn read_settings() -> Result<Value> {
    let path = settings::settings_path();
    let data = std::fs::read(&path).with_context(|| format!("read {}", path.display()))?;
    Ok(serde_json::from_slice(&data)?)
}

fn save_settings(value: Value, restart: bool) -> Result<bool> {
    write_settings(value)?;
    if restart {
        request_restart();
    }
    Ok(restart)
}

fn set_fields(fields: &serde_json::Map<String, Value>, restart: bool) -> Result<bool> {
    let path = settings::settings_path();
    let mut value = match std::fs::read(&path) {
        Ok(data) => serde_json::from_slice::<Value>(&data).unwrap_or_else(|_| json!({})),
        Err(_) => json!({}),
    };
    let Some(object) = value.as_object_mut() else {
        return Err(anyhow!("settings root is not an object"));
    };
    for (key, value) in fields {
        object.insert(key.clone(), value.clone());
    }
    write_settings(value)?;
    if restart {
        request_restart();
    }
    Ok(restart)
}

fn write_settings(value: Value) -> Result<()> {
    let parsed: Settings = serde_json::from_value(value.clone()).context("invalid settings")?;
    validate(&parsed)?;
    let path = settings::settings_path();
    if let Some(parent) = path.parent() {
        std::fs::create_dir_all(parent)?;
    }
    let temporary = PathBuf::from(format!("{}.tmp", path.display()));
    std::fs::write(&temporary, serde_json::to_vec(&value)?)?;
    std::fs::rename(&temporary, &path)?;
    if let Ok(settings) = settings::load_settings(&path) {
        crate::apply_live_settings(&settings);
    }
    Ok(())
}

fn validate(settings: &Settings) -> Result<()> {
    if settings.role > 1 {
        return Err(anyhow!("invalid role"));
    }
    if settings.port == 0 {
        return Err(anyhow!("invalid port"));
    }
    if !settings.network_address.trim().is_empty()
        && settings.network_address.trim().parse::<std::net::IpAddr>().is_err()
    {
        return Err(anyhow!("invalid network address"));
    }
    for value in [
        settings.switch_after_waiting_ms,
        settings.switch_on_double_tap_ms,
        settings.check_clients_every_ms,
    ] {
        if value > 60_000 {
            return Err(anyhow!("invalid switch timing"));
        }
    }
    if settings.dead_corner_size > 100 {
        return Err(anyhow!("invalid dead corner size"));
    }
    if !settings.log_level.is_empty()
        && !matches!(
            settings.log_level.as_str(),
            "Error" | "Warning" | "Note" | "Info" | "Debug" | "Debug1" | "Debug2"
        )
    {
        return Err(anyhow!("invalid log level"));
    }
    if !settings.language.is_empty()
        && settings.language != "zh-Hans"
        && settings.language != "en-US"
    {
        return Err(anyhow!("invalid language"));
    }
    if let Some(grid) = &settings.server_screen_grid {
        if grid.len() != 3 || grid.iter().any(|row| row.len() != 5) {
            return Err(anyhow!("screen grid must be 3x5"));
        }
        let mut names = Vec::new();
        for name in grid.iter().flatten().flatten() {
            if name
                .chars()
                .any(|value| matches!(value, '\r' | '\n' | '\t' | ':'))
            {
                return Err(anyhow!("invalid screen name"));
            }
            let trimmed = name.trim();
            if trimmed.is_empty() {
                continue;
            }
            if names
                .iter()
                .any(|existing: &&str| existing.eq_ignore_ascii_case(trimmed))
            {
                return Err(anyhow!("duplicate screen name"));
            }
            names.push(trimmed);
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn settings() -> Settings {
        Settings::default()
    }

    #[test]
    fn rejects_invalid_role_and_port() {
        let mut value = settings();
        value.role = 2;
        assert!(validate(&value).is_err());
        let mut value = settings();
        value.port = 0;
        assert!(validate(&value).is_err());
    }

    #[test]
    fn accepts_enabled_default_and_disable() {
        let mut value = settings();
        assert!(value.enabled);
        value.enabled = false;
        assert!(validate(&value).is_ok());
    }

    #[test]
    fn allows_plaintext_control_with_file_transfer() {
        let mut value = settings();
        value.use_tls = false;
        value.file_transfer_enabled = true;
        assert!(validate(&value).is_ok());
    }

    #[test]
    fn validates_screen_grid() {
        let mut value = settings();
        value.server_screen_grid = Some(vec![vec![None; 5]; 3]);
        assert!(validate(&value).is_ok());
        value.server_screen_grid = Some(vec![vec![None; 4]; 3]);
        assert!(validate(&value).is_err());
        value.server_screen_grid = Some(vec![
            vec![None, None, Some("pc".into()), None, None],
            vec![None, None, Some("pc".into()), None, None],
            vec![None; 5],
        ]);
        assert!(validate(&value).is_err());
    }
}
