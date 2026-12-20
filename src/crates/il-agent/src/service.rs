use anyhow::{anyhow, Context, Result};
use std::ffi::OsStr;
use std::mem::{size_of, zeroed};
use std::os::windows::ffi::OsStrExt;
use std::path::{Path, PathBuf};
use std::ptr::{null, null_mut};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::OnceLock;
use std::time::{Duration, Instant, SystemTime};

use windows_sys::Win32::Foundation::{CloseHandle, GetLastError, HANDLE};
use windows_sys::Win32::Security::Authorization::ConvertSidToStringSidW;
use windows_sys::Win32::Security::{
    DuplicateTokenEx, GetTokenInformation, SecurityImpersonation, SetTokenInformation,
    TokenPrimary, TokenSessionId, TokenUser, TOKEN_ALL_ACCESS, TOKEN_USER,
};
use windows_sys::Win32::System::RemoteDesktop::{
    WTSFreeMemory, WTSGetActiveConsoleSessionId, WTSQueryUserToken,
};
use windows_sys::Win32::System::Services::{
    ChangeServiceConfigW, CloseServiceHandle, ControlService, CreateServiceW, DeleteService,
    OpenSCManagerW, OpenServiceW, QueryServiceStatus, RegisterServiceCtrlHandlerW,
    SetServiceStatus, StartServiceCtrlDispatcherW, StartServiceW, SC_MANAGER_ALL_ACCESS,
    SERVICE_ACCEPT_SHUTDOWN, SERVICE_ACCEPT_STOP, SERVICE_ALL_ACCESS, SERVICE_AUTO_START,
    SERVICE_CONTROL_SHUTDOWN, SERVICE_CONTROL_STOP, SERVICE_ERROR_NORMAL, SERVICE_RUNNING,
    SERVICE_START_PENDING, SERVICE_STATUS, SERVICE_STATUS_HANDLE, SERVICE_STOPPED,
    SERVICE_TABLE_ENTRYW, SERVICE_WIN32_OWN_PROCESS,
};
use windows_sys::Win32::System::Threading::{
    CreateProcessAsUserW, GetCurrentProcess, OpenProcessToken, TerminateProcess,
    WaitForSingleObject, PROCESS_INFORMATION, STARTUPINFOW,
};

const SERVICE_NAME: &str = "InputLeapSecure";
static STOP: AtomicBool = AtomicBool::new(false);
static STATUS_HANDLE: OnceLock<usize> = OnceLock::new();

fn log(message: &str) {
    crate::log(message);
}

fn wide(value: &str) -> Vec<u16> {
    OsStr::new(value).encode_wide().chain(Some(0)).collect()
}

unsafe extern "system" fn handler(control: u32) {
    if control == SERVICE_CONTROL_STOP || control == SERVICE_CONTROL_SHUTDOWN {
        STOP.store(true, Ordering::SeqCst);
    }
}

fn report(state: u32) {
    if let Some(handle) = STATUS_HANDLE.get() {
        let mut status: SERVICE_STATUS = unsafe { zeroed() };
        status.dwServiceType = SERVICE_WIN32_OWN_PROCESS;
        status.dwCurrentState = state;
        status.dwControlsAccepted = if state == SERVICE_RUNNING {
            SERVICE_ACCEPT_STOP | SERVICE_ACCEPT_SHUTDOWN
        } else {
            0
        };
        unsafe { SetServiceStatus(*handle as SERVICE_STATUS_HANDLE, &status) };
    }
}

unsafe extern "system" fn service_main(_argc: u32, _argv: *mut *mut u16) {
    let name = wide(SERVICE_NAME);
    let handle = RegisterServiceCtrlHandlerW(name.as_ptr(), Some(handler));
    if handle.is_null() {
        return;
    }
    let _ = STATUS_HANDLE.set(handle as usize);
    report(SERVICE_START_PENDING);
    report(SERVICE_RUNNING);
    let base = std::env::var("ProgramData").unwrap_or_else(|_| "C:\\ProgramData".into());
    let log_dir = PathBuf::from(base).join("InputLeap");
    let _ = std::fs::create_dir_all(&log_dir);
    crate::logging::configure("Info", true, log_dir.join("service.log").to_string_lossy().as_ref());
    log("secure: service running");
    let monitor = std::thread::spawn(monitor);
    while !STOP.load(Ordering::SeqCst) {
        std::thread::sleep(Duration::from_millis(200));
    }
    let _ = monitor.join();
    report(SERVICE_STOPPED);
    log("secure: service stopped");
}

fn stop_process(process: &mut HANDLE) {
    if process.is_null() {
        return;
    }
    unsafe {
        TerminateProcess(*process, 0);
        WaitForSingleObject(*process, 2000);
        CloseHandle(*process);
    }
    *process = null_mut();
}

fn reap_process(process: &mut HANDLE) {
    if process.is_null() {
        return;
    }
    let exited = unsafe { WaitForSingleObject(*process, 0) } == 0;
    if exited {
        unsafe { CloseHandle(*process) };
        *process = null_mut();
    }
}

fn find_last_user_data_dir() -> Option<PathBuf> {
    let drive = std::env::var("SystemDrive").unwrap_or_else(|_| "C:".into());
    let users = PathBuf::from(format!("{drive}\\Users"));
    let entries = std::fs::read_dir(&users).ok()?;
    let mut best: Option<(SystemTime, PathBuf)> = None;
    for entry in entries.flatten() {
        let candidate = entry.path().join("AppData\\Local\\InputLeap");
        let Ok(meta) = std::fs::metadata(candidate.join("settings.json")) else {
            continue;
        };
        let Ok(modified) = meta.modified() else {
            continue;
        };
        if best
            .as_ref()
            .map(|(time, _)| modified > *time)
            .unwrap_or(true)
        {
            best = Some((modified, candidate));
        }
    }
    best.map(|(_, dir)| dir)
}

fn read_auto_start(data_dir: &Path) -> bool {
    let Ok(bytes) = std::fs::read(data_dir.join("settings.json")) else {
        return false;
    };
    let Ok(value) = serde_json::from_slice::<serde_json::Value>(&bytes) else {
        return false;
    };
    value
        .get("AutoStart")
        .and_then(|value| value.as_bool())
        .unwrap_or(false)
}

fn monitor() {
    let mut worker: HANDLE = null_mut();
    let mut worker_session: u32 = u32::MAX;
    let mut logon: HANDLE = null_mut();
    let mut logon_session: u32 = u32::MAX;
    let mut observed_login: Option<(u32, String)> = None;
    let mut login_since: Option<Instant> = None;
    let mut last_console_state: Option<(u32, Option<String>)> = None;
    let mut launched_ui: Option<(u32, String)> = None;
    let mut last_logon_attempt: Option<Instant> = None;
    let mut last_ui_attempt: Option<Instant> = None;
    loop {
        if STOP.load(Ordering::SeqCst) {
            stop_process(&mut logon);
            stop_process(&mut worker);
            return;
        }
        reap_process(&mut worker);
        reap_process(&mut logon);
        let session = unsafe { WTSGetActiveConsoleSessionId() };
        if session == u32::MAX {
            stop_process(&mut logon);
            stop_process(&mut worker);
            worker_session = u32::MAX;
            logon_session = u32::MAX;
            observed_login = None;
            login_since = None;
            launched_ui = None;
            std::thread::sleep(Duration::from_millis(300));
            continue;
        }
        if !worker.is_null() && worker_session != session {
            stop_process(&mut worker);
            log(&format!("secure: session changed to {session}"));
        }
        if worker.is_null() {
            match launch_worker(session) {
                Ok(process) => {
                    worker = process;
                    worker_session = session;
                    log(&format!("secure: worker started in session {session}"));
                }
                Err(error) => log(&format!("secure: worker start failed: {error:#}")),
            }
        }
        let sid = console_user_sid(session);
        let console_state = (session, sid.clone());
        if last_console_state.as_ref() != Some(&console_state) {
            last_console_state = Some(console_state);
            stop_stale_user_ui(session);
        }
        let data_dir = find_last_user_data_dir();
        let auto_start = data_dir
            .as_ref()
            .map(|dir| read_auto_start(dir))
            .unwrap_or(false);
        match &sid {
            None => {
                /* 登录界面：只需要键鼠控制，拉起精简 logon-client 喂给安全桌面 worker。 */
                observed_login = None;
                login_since = None;
                launched_ui = None;
                if !logon.is_null() && logon_session != session {
                    stop_process(&mut logon);
                }
                if auto_start {
                    if let Some(dir) = data_dir.as_ref() {
                        if logon.is_null() {
                            let now = Instant::now();
                            if last_logon_attempt
                                .map(|time| now.duration_since(time) >= Duration::from_secs(2))
                                .unwrap_or(true)
                            {
                                last_logon_attempt = Some(now);
                                match launch_logon_client(session, dir) {
                                    Ok(process) => {
                                        logon = process;
                                        logon_session = session;
                                        log(&format!(
                                            "service: logon client started in session {session}"
                                        ));
                                    }
                                    Err(error) => log(&format!(
                                        "service: logon client start failed: {error:#}"
                                    )),
                                }
                            }
                        }
                    }
                } else {
                    stop_process(&mut logon);
                }
            }
            Some(user_sid) => {
                /* 登录后：旧 logon-client 由 Mac 端同名替换自然接手退出，这里不再强杀；
                 * 按 AutoStart 以当前用户身份拉起 UI，拉起用户 Agent 接管完整功能。 */
                let key = (session, user_sid.clone());
                if observed_login.as_ref() != Some(&key) {
                    observed_login = Some(key.clone());
                    login_since = Some(Instant::now());
                    launched_ui = None;
                    last_ui_attempt = None;
                }
                if !logon.is_null()
                    && login_since
                        .map(|time| time.elapsed() >= Duration::from_secs(10))
                        .unwrap_or(false)
                {
                    /* 登录后长时间未自行退出（例如之前未连上对端）则兜底结束，避免与用户 Agent 抢连接。 */
                    stop_process(&mut logon);
                    log("service: stale logon client stopped");
                }
                if auto_start && data_dir.is_some() && launched_ui.as_ref() != Some(&key) {
                    if let Some(app_dir) = std::env::current_exe()
                        .ok()
                        .and_then(|exe| exe.parent().map(|parent| parent.to_path_buf()))
                    {
                        let ui = app_dir.join("InputLeapUI.exe");
                        if ui.exists() {
                            let now = Instant::now();
                            if last_ui_attempt
                                .map(|time| now.duration_since(time) >= Duration::from_secs(3))
                                .unwrap_or(true)
                            {
                                last_ui_attempt = Some(now);
                                match launch_as_user(session, &ui, "--hidden", &app_dir) {
                                    Ok(process) => {
                                        unsafe { CloseHandle(process) };
                                        launched_ui = Some(key.clone());
                                        log(&format!(
                                            "service: user UI launched in session {session}"
                                        ));
                                    }
                                    Err(error) => log(&format!(
                                        "service: user UI launch failed: {error:#}"
                                    )),
                                }
                            }
                        }
                    }
                }
                if !auto_start {
                    launched_ui = Some(key);
                }
            }
        }
        std::thread::sleep(Duration::from_millis(700));
    }
}

/* 单一控制权归属：只允许当前活动控制台会话内的用户界面树运行。
 * 控制台会话/登录状态切换时（例如 RDP 断开后回到登录界面、切换用户），
 * 旧会话（Disconnected）残留的 InputLeapUI 与 Job 内的用户 Agent 必须退出，
 * 否则会与登录界面的 logon-client 争夺同名连接。 */
fn stop_stale_user_ui(active_session: u32) {
    use windows_sys::Win32::Foundation::INVALID_HANDLE_VALUE;
    use windows_sys::Win32::System::Diagnostics::ToolHelp::{
        CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, PROCESSENTRY32W,
        TH32CS_SNAPPROCESS,
    };
    use windows_sys::Win32::System::RemoteDesktop::ProcessIdToSessionId;
    use windows_sys::Win32::System::Threading::{OpenProcess, PROCESS_TERMINATE};
    unsafe {
        let snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if snapshot == INVALID_HANDLE_VALUE {
            return;
        }
        let mut entry: PROCESSENTRY32W = zeroed();
        entry.dwSize = size_of::<PROCESSENTRY32W>() as u32;
        let mut ok = Process32FirstW(snapshot, &mut entry) != 0;
        while ok {
            let len = entry
                .szExeFile
                .iter()
                .position(|value| *value == 0)
                .unwrap_or(0);
            let name = String::from_utf16_lossy(&entry.szExeFile[..len]).to_ascii_lowercase();
            if name == "inputleapui.exe" {
                let mut session = u32::MAX;
                if ProcessIdToSessionId(entry.th32ProcessID, &mut session) != 0
                    && session != active_session
                {
                    let process = OpenProcess(PROCESS_TERMINATE, 0, entry.th32ProcessID);
                    if !process.is_null() {
                        let _ = TerminateProcess(process, 0);
                        CloseHandle(process);
                        log(&format!(
                            "service: stopped stale UI in session {session} (active {active_session})"
                        ));
                    }
                }
            }
            ok = Process32NextW(snapshot, &mut entry) != 0;
        }
        CloseHandle(snapshot);
    }
}

fn launch_system_in_session(session: u32, command_text: &str, desktop_name: &str) -> Result<HANDLE> {
    let mut command: Vec<u16> = OsStr::new(command_text)
        .encode_wide()
        .chain(Some(0))
        .collect();
    let mut token: HANDLE = null_mut();
    if unsafe { OpenProcessToken(GetCurrentProcess(), TOKEN_ALL_ACCESS, &mut token) } == 0 {
        return Err(anyhow!("OpenProcessToken failed: {}", unsafe {
            GetLastError()
        }));
    }
    let mut primary: HANDLE = null_mut();
    let duplicated = unsafe {
        DuplicateTokenEx(
            token,
            TOKEN_ALL_ACCESS,
            null(),
            SecurityImpersonation,
            TokenPrimary,
            &mut primary,
        )
    };
    unsafe { CloseHandle(token) };
    if duplicated == 0 {
        return Err(anyhow!("DuplicateTokenEx failed: {}", unsafe {
            GetLastError()
        }));
    }
    let session_value = session;
    let set = unsafe {
        SetTokenInformation(
            primary,
            TokenSessionId,
            &session_value as *const _ as *mut _,
            size_of::<u32>() as u32,
        )
    };
    if set == 0 {
        unsafe { CloseHandle(primary) };
        return Err(anyhow!("SetTokenInformation failed: {}", unsafe {
            GetLastError()
        }));
    }
    let desktop = wide(desktop_name);
    let mut startup: STARTUPINFOW = unsafe { zeroed() };
    startup.cb = size_of::<STARTUPINFOW>() as u32;
    startup.lpDesktop = desktop.as_ptr() as *mut u16;
    let mut process: PROCESS_INFORMATION = unsafe { zeroed() };
    let created = unsafe {
        CreateProcessAsUserW(
            primary,
            null(),
            command.as_mut_ptr(),
            null(),
            null(),
            0,
            windows_sys::Win32::System::Threading::CREATE_NO_WINDOW
                | windows_sys::Win32::System::Threading::CREATE_UNICODE_ENVIRONMENT,
            null(),
            null(),
            &startup,
            &mut process,
        )
    };
    unsafe { CloseHandle(primary) };
    if created == 0 {
        return Err(anyhow!("CreateProcessAsUser failed: {}", unsafe {
            GetLastError()
        }));
    }
    unsafe { CloseHandle(process.hThread) };
    Ok(process.hProcess)
}

fn launch_worker(session: u32) -> Result<HANDLE> {
    let exe = std::env::current_exe().context("current executable")?;
    let sid = console_user_sid(session).unwrap_or_default();
    let command_text = format!(
        "\"{}\" --secure-worker \"{}\" \"{}\"",
        exe.display(),
        r"\\.\pipe\InputLeapSecure",
        sid
    );
    launch_system_in_session(session, &command_text, "WinSta0\\Winlogon")
}

fn launch_logon_client(session: u32, data_dir: &Path) -> Result<HANDLE> {
    let exe = std::env::current_exe().context("current executable")?;
    let command_text = format!(
        "\"{}\" --logon-client \"{}\"",
        exe.display(),
        data_dir.display()
    );
    launch_system_in_session(session, &command_text, "WinSta0\\Winlogon")
}

fn launch_as_user(
    session: u32,
    exe: &Path,
    arguments: &str,
    workdir: &Path,
) -> Result<HANDLE> {
    use windows_sys::Win32::System::Environment::{CreateEnvironmentBlock, DestroyEnvironmentBlock};
    use windows_sys::Win32::System::Threading::CREATE_UNICODE_ENVIRONMENT;
    let mut token: HANDLE = null_mut();
    if unsafe { WTSQueryUserToken(session, &mut token) } == 0 {
        return Err(anyhow!("WTSQueryUserToken failed: {}", unsafe {
            GetLastError()
        }));
    }
    let mut primary: HANDLE = null_mut();
    let duplicated = unsafe {
        DuplicateTokenEx(
            token,
            TOKEN_ALL_ACCESS,
            null(),
            SecurityImpersonation,
            TokenPrimary,
            &mut primary,
        )
    };
    unsafe { CloseHandle(token) };
    if duplicated == 0 {
        return Err(anyhow!("DuplicateTokenEx failed: {}", unsafe {
            GetLastError()
        }));
    }
    let mut environment: *mut std::ffi::c_void = null_mut();
    let environment_ok = unsafe { CreateEnvironmentBlock(&mut environment, primary, 0) };
    let command_text = format!("\"{}\" {}", exe.display(), arguments);
    let mut command: Vec<u16> = OsStr::new(&command_text)
        .encode_wide()
        .chain(Some(0))
        .collect();
    let workdir_wide = wide(workdir.to_string_lossy().as_ref());
    let desktop = wide("WinSta0\\Default");
    let mut startup: STARTUPINFOW = unsafe { zeroed() };
    startup.cb = size_of::<STARTUPINFOW>() as u32;
    startup.lpDesktop = desktop.as_ptr() as *mut u16;
    let mut process: PROCESS_INFORMATION = unsafe { zeroed() };
    let created = unsafe {
        CreateProcessAsUserW(
            primary,
            null(),
            command.as_mut_ptr(),
            null(),
            null(),
            0,
            CREATE_UNICODE_ENVIRONMENT,
            if environment_ok != 0 {
                environment as *const _
            } else {
                null()
            },
            workdir_wide.as_ptr(),
            &startup,
            &mut process,
        )
    };
    if environment_ok != 0 {
        unsafe { DestroyEnvironmentBlock(environment as *const _) };
    }
    unsafe { CloseHandle(primary) };
    if created == 0 {
        return Err(anyhow!("CreateProcessAsUser failed: {}", unsafe {
            GetLastError()
        }));
    }
    unsafe { CloseHandle(process.hThread) };
    Ok(process.hProcess)
}

fn console_user_sid(session: u32) -> Option<String> {
    unsafe {
        let mut token: HANDLE = null_mut();
        if WTSQueryUserToken(session, &mut token) == 0 {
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
        CloseHandle(token);
        if ok == 0 {
            return None;
        }
        let user = &*(buffer.as_ptr() as *const TOKEN_USER);
        let mut string_ptr = null_mut();
        if ConvertSidToStringSidW(user.User.Sid, &mut string_ptr) == 0 {
            return None;
        }
        let mut length = 0usize;
        while *string_ptr.add(length) != 0 {
            length += 1;
        }
        let value = String::from_utf16_lossy(std::slice::from_raw_parts(string_ptr, length));
        WTSFreeMemory(string_ptr as *mut _);
        Some(value)
    }
}

pub fn run() -> Result<()> {
    let name = wide(SERVICE_NAME);
    let table = [
        SERVICE_TABLE_ENTRYW {
            lpServiceName: name.as_ptr() as *mut u16,
            lpServiceProc: Some(service_main),
        },
        SERVICE_TABLE_ENTRYW {
            lpServiceName: null_mut(),
            lpServiceProc: None,
        },
    ];
    if unsafe { StartServiceCtrlDispatcherW(table.as_ptr()) } == 0 {
        return Err(anyhow!("StartServiceCtrlDispatcher failed: {}", unsafe {
            GetLastError()
        }));
    }
    Ok(())
}

pub fn install() -> Result<()> {
    let exe = std::env::current_exe().context("current executable")?;
    let name = wide(SERVICE_NAME);
    let display = wide("InputLeap Secure Desktop");
    unsafe {
        let manager = OpenSCManagerW(null(), null(), SC_MANAGER_ALL_ACCESS);
        if manager.is_null() {
            return Err(anyhow!("OpenSCManager failed: {}", GetLastError()));
        }
        if let Some(existing) = stop_existing(manager, &name) {
            CloseServiceHandle(existing);
        }
        let binary = format!("\"{}\" --service", exe.display());
        let binary = wide(&binary);
        let mut service = CreateServiceW(
            manager,
            name.as_ptr(),
            display.as_ptr(),
            SERVICE_ALL_ACCESS,
            SERVICE_WIN32_OWN_PROCESS,
            SERVICE_AUTO_START,
            SERVICE_ERROR_NORMAL,
            binary.as_ptr(),
            null(),
            null_mut(),
            null(),
            null(),
            null(),
        );
        if service.is_null() && GetLastError() == 1073 {
            service = OpenServiceW(manager, name.as_ptr(), SERVICE_ALL_ACCESS);
            if !service.is_null() {
                let _ = ChangeServiceConfigW(
                    service,
                    SERVICE_WIN32_OWN_PROCESS,
                    SERVICE_AUTO_START,
                    SERVICE_ERROR_NORMAL,
                    binary.as_ptr(),
                    null(),
                    null_mut(),
                    null(),
                    null(),
                    null(),
                    display.as_ptr(),
                );
            }
        }
        if service.is_null() {
            CloseServiceHandle(manager);
            return Err(anyhow!("CreateService failed: {}", GetLastError()));
        }
        if StartServiceW(service, 0, null()) == 0 && GetLastError() != 1056 {
            let error = GetLastError();
            CloseServiceHandle(service);
            CloseServiceHandle(manager);
            return Err(anyhow!("StartService failed: {error}"));
        }
        CloseServiceHandle(service);
        CloseServiceHandle(manager);
    }
    /* 清理旧版复制到 ProgramData 的服务副本；新服务直接运行安装目录 exe。 */
    let base = std::env::var("ProgramData").unwrap_or_else(|_| "C:\\ProgramData".into());
    let directory = PathBuf::from(base).join("InputLeap");
    for _ in 0..5 {
        if std::fs::remove_dir_all(directory.join("service")).is_err() {
            std::thread::sleep(Duration::from_millis(100));
        } else {
            break;
        }
    }
    let _ = std::fs::remove_file(directory.join("source.txt"));
    log("secure: service installed");
    Ok(())
}

fn stop_existing(
    manager: windows_sys::Win32::System::Services::SC_HANDLE,
    name: &[u16],
) -> Option<windows_sys::Win32::System::Services::SC_HANDLE> {
    unsafe {
        let service = OpenServiceW(manager, name.as_ptr(), SERVICE_ALL_ACCESS);
        if service.is_null() {
            return None;
        }
        let mut status: SERVICE_STATUS = zeroed();
        if QueryServiceStatus(service, &mut status) != 0 && status.dwCurrentState != SERVICE_STOPPED
        {
            let mut ignored: SERVICE_STATUS = zeroed();
            ControlService(service, SERVICE_CONTROL_STOP, &mut ignored);
            for _ in 0..100 {
                if QueryServiceStatus(service, &mut status) != 0
                    && status.dwCurrentState == SERVICE_STOPPED
                {
                    break;
                }
                std::thread::sleep(Duration::from_millis(100));
            }
        }
        Some(service)
    }
}

pub fn uninstall() -> Result<()> {
    let name = wide(SERVICE_NAME);
    unsafe {
        let manager = OpenSCManagerW(null(), null(), SC_MANAGER_ALL_ACCESS);
        if manager.is_null() {
            return Err(anyhow!("OpenSCManager failed: {}", GetLastError()));
        }
        let service = OpenServiceW(manager, name.as_ptr(), SERVICE_ALL_ACCESS);
        if service.is_null() {
            CloseServiceHandle(manager);
            return Ok(());
        }
        let mut status: SERVICE_STATUS = zeroed();
        ControlService(service, SERVICE_CONTROL_STOP, &mut status);
        for _ in 0..100 {
            if QueryServiceStatus(service, &mut status) != 0
                && status.dwCurrentState == SERVICE_STOPPED
            {
                break;
            }
            std::thread::sleep(Duration::from_millis(100));
        }
        DeleteService(service);
        CloseServiceHandle(service);
        CloseServiceHandle(manager);
    }
    /* 卸载时彻底清理机器级文件，不在 C 盘留下目录。 */
    let base = std::env::var("ProgramData").unwrap_or_else(|_| "C:\\ProgramData".into());
    let directory = PathBuf::from(base).join("InputLeap");
    for _ in 0..10 {
        if !directory.exists() || std::fs::remove_dir_all(&directory).is_ok() {
            break;
        }
        std::thread::sleep(std::time::Duration::from_millis(200));
    }
    log("secure: service uninstalled");
    Ok(())
}
