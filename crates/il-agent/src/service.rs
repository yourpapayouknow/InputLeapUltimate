use anyhow::{anyhow, Context, Result};
use std::ffi::OsStr;
use std::mem::{size_of, zeroed};
use std::os::windows::ffi::OsStrExt;
use std::ptr::{null, null_mut};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::OnceLock;
use std::time::Duration;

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
    log("secure: service running");
    let monitor = std::thread::spawn(monitor);
    while !STOP.load(Ordering::SeqCst) {
        std::thread::sleep(Duration::from_millis(200));
    }
    let _ = monitor.join();
    report(SERVICE_STOPPED);
    log("secure: service stopped");
}

fn monitor() {
    let mut worker: HANDLE = null_mut();
    let mut worker_session: u32 = u32::MAX;
    loop {
        if STOP.load(Ordering::SeqCst) {
            if !worker.is_null() {
                unsafe {
                    TerminateProcess(worker, 0);
                    CloseHandle(worker);
                }
            }
            return;
        }
        if !worker.is_null() {
            let result = unsafe { WaitForSingleObject(worker, 0) };
            if result == 0 {
                unsafe { CloseHandle(worker) };
                worker = null_mut();
            }
        }
        let session = unsafe { WTSGetActiveConsoleSessionId() };
        if !worker.is_null() && session != u32::MAX && worker_session != session {
            unsafe {
                TerminateProcess(worker, 0);
                CloseHandle(worker);
            }
            worker = null_mut();
            log(&format!("secure: session changed to {session}"));
        }
        if worker.is_null() && session != u32::MAX {
            match launch_worker(session) {
                Ok(process) => {
                    worker = process;
                    worker_session = session;
                    log(&format!("secure: worker started in session {session}"));
                }
                Err(error) => log(&format!("secure: worker start failed: {error:#}")),
            }
        }
        std::thread::sleep(Duration::from_millis(700));
    }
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
    let mut command: Vec<u16> = OsStr::new(&command_text)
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
    let desktop = wide("WinSta0\\Winlogon");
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
    let base = std::env::var("ProgramData").unwrap_or_else(|_| "C:\\ProgramData".into());
    let directory = std::path::PathBuf::from(base)
        .join("InputLeap")
        .join("service");
    std::fs::create_dir_all(&directory)?;
    let installed = directory.join("il-agent.exe");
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
        if exe != installed {
            std::fs::copy(&exe, &installed)
                .with_context(|| format!("copy service binary to {}", installed.display()))?;
        }
        /* 记录应用来源，worker 据此自动更新（升级无需用户操作）。 */
        let _ = std::fs::write(directory.join("source.txt"), exe.display().to_string());
        let binary = format!("\"{}\" --service", installed.display());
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
    let directory = std::path::PathBuf::from(base).join("InputLeap");
    for _ in 0..10 {
        if std::fs::remove_dir_all(directory.join("service")).is_err() {
            std::thread::sleep(std::time::Duration::from_millis(200));
        } else {
            break;
        }
    }
    let _ = std::fs::remove_file(directory.join("secure.log"));
    let _ = std::fs::remove_dir(&directory);
    log("secure: service uninstalled");
    Ok(())
}
