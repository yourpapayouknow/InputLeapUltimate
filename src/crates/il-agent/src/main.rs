#![windows_subsystem = "windows"]

mod capture;
mod cleanup;
mod clipboard;
mod control;
mod filehost;
mod hotkey;
mod input;
mod ipc;
mod logging;
mod quic;
mod screensaver;
mod secure;
mod server;
mod service;
mod session;
mod settings;
mod tls;

use std::ffi::OsStr;
use std::mem::{size_of, zeroed};
use std::os::windows::ffi::OsStrExt;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::ptr::{null, null_mut};
use std::sync::atomic::{AtomicBool, AtomicIsize, Ordering};

use tokio::sync::{broadcast, watch};
use windows_sys::Win32::Foundation::{
    CloseHandle, GetLastError, ERROR_ALREADY_EXISTS, HANDLE, HWND,
};
use windows_sys::Win32::Security::{
    GetTokenInformation, TokenElevation, TOKEN_ELEVATION, TOKEN_QUERY,
};
use windows_sys::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, PROCESSENTRY32W, TH32CS_SNAPPROCESS,
};
use windows_sys::Win32::System::LibraryLoader::GetModuleHandleW;
use windows_sys::Win32::System::Threading::{CreateMutexW, OpenProcess, TerminateProcess, PROCESS_TERMINATE};
use windows_sys::Win32::System::Threading::{GetCurrentProcess, OpenProcessToken};
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{RegisterHotKey, UnregisterHotKey};
use windows_sys::Win32::UI::Shell::{
    Shell_NotifyIconW, NIF_ICON, NIF_INFO, NIF_MESSAGE, NIF_TIP, NIIF_INFO, NIIF_WARNING,
    NIM_ADD, NIM_DELETE, NIM_MODIFY, NOTIFYICONDATAW,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    AppendMenuW, CreatePopupMenu, CreateWindowExW, DefWindowProcW, DestroyMenu, DestroyWindow,
    DispatchMessageW, GetCursorPos, GetMessageW, GetWindowLongPtrW, LoadIconW, LoadImageW,
    PostMessageW, PostQuitMessage, RegisterClassW, SetForegroundWindow, SetWindowLongPtrW,
    TrackPopupMenu, TranslateMessage, GWLP_USERDATA, IDI_APPLICATION, IMAGE_ICON, LR_DEFAULTCOLOR,
    MF_SEPARATOR, MF_STRING, MSG, TPM_BOTTOMALIGN, TPM_LEFTALIGN, TPM_RETURNCMD, WM_APP, WM_CLOSE,
    WM_COMMAND, WM_CONTEXTMENU, WM_DESTROY, WM_DISPLAYCHANGE, WM_LBUTTONUP, WM_NULL, WM_RBUTTONUP,
    WM_SETTINGCHANGE, WNDCLASSW, WS_EX_TOOLWINDOW, WS_POPUP,
};

const TRAY_CALLBACK: u32 = WM_APP + 1;
const MSG_TRAY_SYNC: u32 = WM_APP + 2;
const MSG_HOTKEY_SYNC: u32 = WM_APP + 3;
const WM_HOTKEY: u32 = 0x0312;
const MENU_OPEN_UI: usize = 1;
const MENU_RELOAD: usize = 2;
const MENU_EXIT: usize = 3;

static AGENT_HWND: AtomicIsize = AtomicIsize::new(0);
static TRAY_VISIBLE: AtomicBool = AtomicBool::new(true);
static LOGON_MODE: AtomicBool = AtomicBool::new(false);
static HOTKEY_TX: std::sync::Mutex<Option<tokio::sync::mpsc::UnboundedSender<u32>>> =
    std::sync::Mutex::new(None);
static HOTKEY_CHORD_LIST: std::sync::Mutex<Vec<String>> = std::sync::Mutex::new(Vec::new());

pub(crate) fn set_hotkey_sender(tx: tokio::sync::mpsc::UnboundedSender<u32>) {
    if let Ok(mut slot) = HOTKEY_TX.lock() {
        *slot = Some(tx);
    }
}

struct AgentState {
    hwnd: HWND,
    ui_path: PathBuf,
    tray_added: bool,
}

/* 与旧版 WinUI 一致：PerMonitorV2（物理像素），协议坐标与注入统一为绝对分辨率。 */
#[link(name = "user32")]
extern "system" {
    fn SetProcessDpiAwarenessContext(value: isize) -> i32;
}

fn set_per_monitor_v2() {
    const PER_MONITOR_AWARE_V2: isize = -4;
    unsafe {
        SetProcessDpiAwarenessContext(PER_MONITOR_AWARE_V2);
    }
}

fn wide(value: &str) -> Vec<u16> {
    OsStr::new(value).encode_wide().chain(Some(0)).collect()
}

fn is_elevated() -> bool {
    unsafe {
        let mut token = null_mut();
        if OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token) == 0 {
            return false;
        }
        let mut elevation: TOKEN_ELEVATION = zeroed();
        let mut size = 0u32;
        let ok = GetTokenInformation(
            token,
            TokenElevation,
            &mut elevation as *mut _ as *mut _,
            size_of::<TOKEN_ELEVATION>() as u32,
            &mut size,
        );
        CloseHandle(token);
        ok != 0 && elevation.TokenIsElevated != 0
    }
}

pub(crate) fn log(message: &str) {
    logging::info(message);
}

/* 托盘气泡通知：批量文件接收/就绪/超时的用户反馈。 */
pub(crate) fn tray_notify(message: &str) {
    let hwnd = AGENT_HWND.load(Ordering::Relaxed);
    if hwnd == 0 || !TRAY_VISIBLE.load(Ordering::Relaxed) {
        log(&format!("notify: {message}"));
        return;
    }
    unsafe {
        let mut data: NOTIFYICONDATAW = zeroed();
        data.cbSize = size_of::<NOTIFYICONDATAW>() as u32;
        data.hWnd = hwnd as HWND;
        data.uID = 1;
        data.uFlags = NIF_INFO;
        data.dwInfoFlags = NIIF_INFO;
        let title = wide("InputLeap");
        for (index, value) in title.iter().take(63).enumerate() {
            data.szInfoTitle[index] = *value;
        }
        let body = wide(message);
        for (index, value) in body.iter().take(255).enumerate() {
            data.szInfo[index] = *value;
        }
        let ok = Shell_NotifyIconW(NIM_MODIFY, &data);
        log(&format!("notify ({ok}): {message}"));
    }
}

pub(crate) fn request_quit() {
    let hwnd = AGENT_HWND.load(Ordering::Relaxed);
    if hwnd != 0 {
        log("ipc: quit requested");
        let _ = unsafe { PostMessageW(hwnd as HWND, WM_CLOSE, 0, 0) };
    }
}

pub(crate) fn apply_live_settings(settings: &settings::Settings) {
    logging::configure(&settings.log_level, settings.log_to_file, &settings.log_file);
    TRAY_VISIBLE.store(
        settings.show_tray_icon && !LOGON_MODE.load(Ordering::SeqCst),
        Ordering::Relaxed,
    );
    if let Ok(mut chords) = HOTKEY_CHORD_LIST.lock() {
        *chords = settings.hotkeys.iter().map(|hotkey| hotkey.key.clone()).collect();
    }
    let hwnd = AGENT_HWND.load(Ordering::Relaxed);
    if hwnd != 0 {
        unsafe {
            let _ = PostMessageW(hwnd as HWND, MSG_TRAY_SYNC, 0, 0);
            let _ = PostMessageW(hwnd as HWND, MSG_HOTKEY_SYNC, 0, 0);
        }
    }
}

fn refresh_hotkey_chords(settings: &settings::Settings) {
    if let Ok(mut chords) = HOTKEY_CHORD_LIST.lock() {
        *chords = settings.hotkeys.iter().map(|hotkey| hotkey.key.clone()).collect();
    }
}

// RegisterHotKey is thread-affine; this must run on the agent window's message thread.
const MAX_HOTKEYS: i32 = 32;

unsafe fn sync_hotkeys(hwnd: HWND) {
    for id in 1..=MAX_HOTKEYS {
        let _ = UnregisterHotKey(hwnd, id);
    }
    let strings = HOTKEY_CHORD_LIST
        .lock()
        .map(|values| values.clone())
        .unwrap_or_default();
    let mut chords = Vec::new();
    for (index, value) in strings.iter().enumerate() {
        if index as i32 >= MAX_HOTKEYS {
            break;
        }
        let Some((modifiers, key)) = hotkey::parse_chord(value) else {
            continue;
        };
        let id = index as i32 + 1;
        if RegisterHotKey(hwnd, id, modifiers, key) == 0 {
            log(&format!(
                "hotkey register failed: {value} ({})",
                GetLastError()
            ));
        } else {
            chords.push((modifiers, key));
            log(&format!("hotkey registered: {value}"));
        }
    }
    crate::capture::set_hotkey_chords(chords);
}

fn executable_dir() -> PathBuf {
    std::env::current_exe()
        .ok()
        .and_then(|path| path.parent().map(Path::to_path_buf))
        .unwrap_or_else(|| PathBuf::from("."))
}

fn find_ui() -> PathBuf {
    let directory = executable_dir();
    // 依次覆盖：与 Agent 同目录、仓库根 build/、开发时 target\release 上两级。
    let mut candidates = vec![
        directory.join("InputLeapUI.exe"),
        directory.join("build/InputLeapUI.exe"),
        directory.join("../build/InputLeapUI.exe"),
    ];
    if let Some(parent) = directory.parent() {
        candidates.push(parent.join("build/InputLeapUI.exe"));
    }
    candidates
        .into_iter()
        .find(|path| path.exists())
        .unwrap_or_else(|| PathBuf::from("InputLeapUI.exe"))
}

unsafe fn state_of(hwnd: HWND) -> *mut AgentState {
    GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut AgentState
}

#[allow(clippy::manual_dangling_ptr)]
unsafe fn add_tray(state: &mut AgentState) {
    let mut data: NOTIFYICONDATAW = zeroed();
    data.cbSize = size_of::<NOTIFYICONDATAW>() as u32;
    data.hWnd = state.hwnd;
    data.uID = 1;
    data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
    data.uCallbackMessage = TRAY_CALLBACK;
    let instance = GetModuleHandleW(null());
    let mut icon = LoadImageW(
        instance,
        1 as *const u16,
        IMAGE_ICON,
        16,
        16,
        LR_DEFAULTCOLOR,
    );
    if icon.is_null() {
        icon = LoadIconW(null_mut(), IDI_APPLICATION);
    }
    data.hIcon = icon;
    let tip: Vec<u16> = "InputLeap Agent".encode_utf16().take(127).collect();
    for (index, value) in tip.iter().enumerate() {
        data.szTip[index] = *value;
    }
    if Shell_NotifyIconW(NIM_ADD, &data) != 0 {
        state.tray_added = true;
        log("tray icon added");
    } else {
        log("tray icon add failed");
    }
}

unsafe fn remove_tray(state: &mut AgentState) {
    if !state.tray_added {
        return;
    }
    let mut data: NOTIFYICONDATAW = zeroed();
    data.cbSize = size_of::<NOTIFYICONDATAW>() as u32;
    data.hWnd = state.hwnd;
    data.uID = 1;
    let _ = Shell_NotifyIconW(NIM_DELETE, &data);
    state.tray_added = false;
}

unsafe fn open_ui(state: &AgentState) {
    log(&format!("opening UI: {}", state.ui_path.display()));
    // Launch through Explorer so an elevated Agent does not spawn an elevated UI.
    match Command::new("explorer.exe").arg(&state.ui_path).spawn() {
        Ok(_) => {}
        Err(error) => {
            log(&format!("explorer launch failed: {error}; falling back"));
            if let Err(error) = Command::new(&state.ui_path).spawn() {
                log(&format!("failed to open UI: {error}"));
            }
        }
    }
}

unsafe fn show_menu(state: &mut AgentState) {
    let menu = CreatePopupMenu();
    if menu.is_null() {
        return;
    }
    let open = wide("打开界面");
    let reload = wide("重新加载");
    let exit = wide("退出");
    AppendMenuW(menu, MF_STRING, MENU_OPEN_UI, open.as_ptr());
    AppendMenuW(menu, MF_STRING, MENU_RELOAD, reload.as_ptr());
    AppendMenuW(menu, MF_SEPARATOR, 0, null());
    AppendMenuW(menu, MF_STRING, MENU_EXIT, exit.as_ptr());

    let mut point = zeroed();
    GetCursorPos(&mut point);
    SetForegroundWindow(state.hwnd);
    let command = TrackPopupMenu(
        menu,
        TPM_RETURNCMD | TPM_LEFTALIGN | TPM_BOTTOMALIGN,
        point.x,
        point.y,
        0,
        state.hwnd,
        null(),
    );
    let _ = PostMessageW(state.hwnd, WM_NULL, 0, 0);
    let _ = DestroyMenu(menu);

    match command as usize {
        MENU_OPEN_UI => open_ui(state),
        MENU_RELOAD => ipc::request_restart(),
        MENU_EXIT => {
            DestroyWindow(state.hwnd);
        }
        _ => {}
    }
}

unsafe extern "system" fn window_proc(
    hwnd: HWND,
    message: u32,
    wparam: usize,
    lparam: isize,
) -> isize {
    match message {
        TRAY_CALLBACK => {
            let state = state_of(hwnd);
            if state.is_null() {
                return 0;
            }
            let event = lparam as u32;
            if event == WM_RBUTTONUP || event == WM_CONTEXTMENU {
                show_menu(&mut *state);
            } else if event == WM_LBUTTONUP {
                open_ui(&*state);
            }
            0
        }
        WM_COMMAND => {
            let state = state_of(hwnd);
            if !state.is_null() {
                match wparam & 0xffff {
                    MENU_OPEN_UI => open_ui(&*state),
                    MENU_RELOAD => ipc::request_restart(),
                    MENU_EXIT => {
                        DestroyWindow(hwnd);
                    }
                    _ => {}
                }
            }
            0
        }
        MSG_HOTKEY_SYNC => {
            sync_hotkeys(hwnd);
            0
        }
        MSG_TRAY_SYNC => {
            let state = state_of(hwnd);
            if !state.is_null() {
                let show = TRAY_VISIBLE.load(Ordering::Relaxed);
                if show && !(*state).tray_added {
                    add_tray(&mut *state);
                } else if !show && (*state).tray_added {
                    remove_tray(&mut *state);
                }
            }
            0
        }
        WM_HOTKEY => {
            log(&format!("hotkey action {}", wparam));
            let id = wparam as u32;
            if (1..=MAX_HOTKEYS as u32).contains(&id) {
                if let Ok(slot) = HOTKEY_TX.lock() {
                    if let Some(sender) = slot.as_ref() {
                        let _ = sender.send(id - 1);
                    }
                }
            }
            0
        }
        WM_DISPLAYCHANGE | WM_SETTINGCHANGE => {
            input::mark_display_changed();
            0
        }
        WM_CLOSE => {
            DestroyWindow(hwnd);
            0
        }
        WM_DESTROY => {
            let state = state_of(hwnd);
            if !state.is_null() {
                remove_tray(&mut *state);
            }
            PostQuitMessage(0);
            0
        }
        _ => DefWindowProcW(hwnd, message, wparam, lparam),
    }
}

unsafe fn create_window(state: *mut AgentState) -> HWND {
    let instance = GetModuleHandleW(null());
    let class_name = wide("InputLeapAgentWindow");
    let title = wide("InputLeap Agent");
    let window_class = WNDCLASSW {
        lpfnWndProc: Some(window_proc),
        hInstance: instance,
        lpszClassName: class_name.as_ptr(),
        ..zeroed()
    };
    if RegisterClassW(&window_class) == 0 {
        log(&format!("RegisterClassW failed: {}", GetLastError()));
        return null_mut();
    }
    let hwnd = CreateWindowExW(
        WS_EX_TOOLWINDOW,
        class_name.as_ptr(),
        title.as_ptr(),
        WS_POPUP,
        0,
        0,
        0,
        0,
        null_mut(),
        null_mut(),
        instance,
        state as *mut _,
    );
    if hwnd.is_null() {
        log(&format!("CreateWindowExW failed: {}", GetLastError()));
        return null_mut();
    }
    SetWindowLongPtrW(hwnd, GWLP_USERDATA, state as isize);
    hwnd
}

fn acquire_instance() -> HANDLE {
    let name = if LOGON_MODE.load(Ordering::SeqCst) {
        wide("Local\\InputLeapLogonClient")
    } else {
        wide("Local\\InputLeapAgent")
    };
    let handle = unsafe { CreateMutexW(null(), 1, name.as_ptr()) };
    if handle.is_null() {
        log(&format!("CreateMutexW failed: {}", unsafe {
            GetLastError()
        }));
        return null_mut();
    }
    if unsafe { GetLastError() } == ERROR_ALREADY_EXISTS {
        unsafe { CloseHandle(handle) };
        log("another InputLeap agent is already running");
        return null_mut();
    }
    handle
}

fn stop_apps() {
    unsafe {
        let snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if snapshot == windows_sys::Win32::Foundation::INVALID_HANDLE_VALUE {
            return;
        }
        let mut entry: PROCESSENTRY32W = zeroed();
        entry.dwSize = size_of::<PROCESSENTRY32W>() as u32;
        let self_pid = std::process::id();
        let mut ok = Process32FirstW(snapshot, &mut entry) != 0;
        while ok {
            let len = entry
                .szExeFile
                .iter()
                .position(|value| *value == 0)
                .unwrap_or(0);
            let name = String::from_utf16_lossy(&entry.szExeFile[..len]).to_ascii_lowercase();
            if entry.th32ProcessID != self_pid
                && matches!(
                    name.as_str(),
                    "inputleapui.exe" | "inputleapfilehost.exe" | "il-agent.exe"
                )
            {
                let process = OpenProcess(PROCESS_TERMINATE, 0, entry.th32ProcessID);
                if !process.is_null() {
                    let _ = TerminateProcess(process, 0);
                    CloseHandle(process);
                }
            }
            ok = Process32NextW(snapshot, &mut entry) != 0;
        }
        CloseHandle(snapshot);
    }
}

fn logon_settings(mut settings: settings::Settings, logon: bool) -> settings::Settings {
    if logon {
        settings.clipboard_sharing_enabled = false;
        settings.file_transfer_enabled = false;
    }
    settings
}

fn main() {
    set_per_monitor_v2();
    let args: Vec<String> = std::env::args().collect();
    if args.iter().any(|arg| arg == "--stop-apps") {
        stop_apps();
        return;
    }
    let logon_client = args.iter().any(|arg| arg == "--logon-client");
    if let Some(position) = args
        .iter()
        .position(|arg| arg == "--logon-client" || arg == "--data-dir")
    {
        if let Some(dir) = args.get(position + 1) {
            settings::set_data_dir(PathBuf::from(dir));
        }
    }
    if logon_client {
        LOGON_MODE.store(true, Ordering::SeqCst);
    }
    if let Some(position) = args.iter().position(|arg| arg == "--clipboard-helper") {
        let result = args
            .get(position + 1)
            .map(|path| clipboard::run_helper(path))
            .unwrap_or(1);
        std::process::exit(result);
    }
    let self_test = args.iter().any(|arg| arg == "--self-test");
    let test_control = args.iter().any(|arg| arg == "--test-control");
    let elevated = is_elevated();
    if args.iter().any(|arg| arg == "--install-service") {
        match service::install() {
            Ok(()) => log("secure service installed"),
            Err(error) => log(&format!("secure service install failed: {error:#}")),
        }
        return;
    }
    if args.iter().any(|arg| arg == "--uninstall-service") {
        match service::uninstall() {
            Ok(()) => log("secure service uninstalled"),
            Err(error) => log(&format!("secure service uninstall failed: {error:#}")),
        }
        return;
    }
    if args.iter().any(|arg| arg == "--secure-escape") {
        match secure::send_test_escape() {
            Ok(()) => log("secure test escape sent"),
            Err(error) => log(&format!("secure test escape failed: {error:#}")),
        }
        return;
    }
    if args.iter().any(|arg| arg == "--service") {
        if let Err(error) = service::run() {
            log(&format!("secure service stopped: {error:#}"));
        }
        return;
    }
    if let Some(index) = args.iter().position(|arg| arg == "--secure-worker") {
        let pipe = args
            .get(index + 1)
            .cloned()
            .unwrap_or_else(|| secure::PIPE_NAME.to_string());
        let sid = args.get(index + 2).cloned().unwrap_or_default();
        if let Err(error) = secure::run_worker(&pipe, &sid) {
            log(&format!("secure worker stopped: {error:#}"));
        }
        return;
    }
    log(&format!("agent start elevated={elevated}"));

    if test_control {
        let path = settings::settings_path();
        let settings = settings::load_settings(&path).unwrap_or_else(|error| {
            log(&format!("settings load failed: {error}"));
            settings::Settings::default()
        });
        log(&format!(
            "settings role={} host={} port={} tls={}",
            settings.role, settings.server_host, settings.port, settings.use_tls
        ));
        let runtime = match tokio::runtime::Builder::new_multi_thread()
            .enable_all()
            .build()
        {
            Ok(runtime) => runtime,
            Err(error) => {
                log(&format!("runtime build failed: {error}"));
                return;
            }
        };
        match runtime.block_on(control::test_control(&settings)) {
            Ok(()) => log("control test ok"),
            Err(error) => log(&format!("control test failed: {error:#}")),
        }
        return;
    }

    let mutex = acquire_instance();
    if mutex.is_null() {
        return;
    }

    let mut state = Box::new(AgentState {
        hwnd: null_mut(),
        ui_path: find_ui(),
        tray_added: false,
    });
    let state_ptr = &mut *state as *mut AgentState;
    unsafe {
        let hwnd = create_window(state_ptr);
        if hwnd.is_null() {
            CloseHandle(mutex);
            return;
        }
        state.hwnd = hwnd;
        AGENT_HWND.store(hwnd as isize, Ordering::Relaxed);
        log("agent window created");

        if self_test {
            log("self-test ok");
            remove_tray(&mut state);
            DestroyWindow(hwnd);
            CloseHandle(mutex);
            return;
        }

        let settings_path = settings::settings_path();
        let initial_settings = match settings::load_settings(&settings_path) {
            Ok(settings) => settings,
            Err(error) => {
                log(&format!("settings load failed: {error:#}"));
                ipc::error(format!("settings load failed: {error:#}"));
                settings::Settings {
                    enabled: false,
                    ..Default::default()
                }
            }
        };
        logging::configure(
            &initial_settings.log_level,
            initial_settings.log_to_file,
            &initial_settings.log_file,
        );
        TRAY_VISIBLE.store(
            initial_settings.show_tray_icon && !logon_client,
            Ordering::Relaxed,
        );
        if initial_settings.show_tray_icon && !logon_client {
            add_tray(&mut state);
        }
        refresh_hotkey_chords(&initial_settings);
        sync_hotkeys(hwnd);
        {
            {
                let path = settings_path.clone();
                std::thread::spawn(move || {
                    let runtime = match tokio::runtime::Builder::new_multi_thread()
                        .enable_all()
                        .build()
                    {
                        Ok(runtime) => runtime,
                        Err(error) => {
                            log(&format!("runtime build failed: {error}"));
                            return;
                        }
                    };
                    let (quic_tx, _) = broadcast::channel(64);
                    let (capture_tx, _) = broadcast::channel(256);
                    if !logon_client {
                        cleanup::start(
                            &runtime,
                            vec![
                                initial_settings.transfer_directory(),
                                session::outgoing_cache_directory(),
                            ],
                        );
                    }
                    let (restart_tx, mut restart_rx) = watch::channel(0u64);
                    ipc::set_restart_sender(restart_tx);
                    if !logon_client {
                        runtime.spawn(async {
                            if let Err(error) = ipc::serve().await {
                                log(&format!("ipc stopped: {error:#}"));
                            }
                        });
                    }
                    secure::start(&runtime);
                    let (ssl, cache) = {
                        let ssl = path
                            .parent()
                            .map(|parent| parent.join("SSL"))
                            .unwrap_or_else(|| PathBuf::from("SSL"));
                        (ssl, initial_settings.transfer_directory())
                    };
                    let trusted = {
                        let mut values = tls::read_fingerprints(
                            &ssl.join("Fingerprints").join("TrustedServers.txt"),
                        )
                        .unwrap_or_default();
                        values.extend(
                            tls::read_fingerprints(
                                &ssl.join("Fingerprints").join("TrustedClients.txt"),
                            )
                            .unwrap_or_default(),
                        );
                        values.sort_unstable();
                        values.dedup();
                        values
                    };
                    /* QUIC 接收器是文件链路的入口，启动失败（端口占用、证书尚未就绪）
                     * 不能就此放弃：每 5 秒重试，直到监听成功。 */
                    if !logon_client {
                        let ssl = ssl.clone();
                        let trusted = trusted.clone();
                        let cache = cache.clone();
                        let quic_tx = quic_tx.clone();
                        runtime.spawn(async move {
                            loop {
                                let identity = match tls::load_identity(&ssl.join("InputLeap.pem")) {
                                    Ok(identity) => identity,
                                    Err(error) => {
                                        log(&format!("quic identity unavailable: {error:#}"));
                                        tokio::time::sleep(std::time::Duration::from_secs(5)).await;
                                        continue;
                                    }
                                };
                                match quic::start_receiver(
                                    identity,
                                    trusted.clone(),
                                    cache.clone(),
                                    quic_tx.clone(),
                                )
                                .await
                                {
                                    Ok(()) => break,
                                    Err(error) => {
                                        log(&format!("quic receiver unavailable: {error:#}"));
                                        tokio::time::sleep(std::time::Duration::from_secs(5)).await;
                                    }
                                }
                            }
                        });
                    }
                    runtime.block_on(async move {
                    let mut settings = logon_settings(initial_settings, logon_client);
                    loop {
                        let client = settings.client();
                        ipc::init(&settings, if client { "client" } else { "server" }, elevated);
                        if !settings.enabled {
                            if !client {
                                let center = capture::primary_center();
                                capture::enter(center.0, center.1);
                                capture::stop();
                                ipc::server_state(0, 0);
                            }
                            tokio::select! {
                                _ = tokio::time::sleep(std::time::Duration::from_millis(500)) => {}
                                _ = restart_rx.changed() => {}
                            }
                            if let Ok(next) = settings::load_settings(&path) {
                                settings = logon_settings(next, logon_client);
                            }
                            continue;
                        }
                        if !client {
                            if logon_client {
                                log("logon client: server role is not supported at logon screen");
                                tokio::time::sleep(std::time::Duration::from_millis(500)).await;
                                if let Ok(next) = settings::load_settings(&path) {
                                    settings = logon_settings(next, logon_client);
                                }
                                continue;
                            }
                            if let Err(error) = capture::start(capture_tx.clone()) {
                                log(&format!("capture unavailable: {error:#}"));
                            }
                        }
                        let run_settings = settings.clone();
                        let mut quic_rx = quic_tx.subscribe();
                        let capture_rx = capture_tx.subscribe();
                        let result = tokio::select! {
                            result = async move {
                                if client {
                                    if logon_client {
                                        session::connect_once(&run_settings, &mut quic_rx).await
                                    } else {
                                        session::run_client(run_settings, quic_rx).await
                                    }
                                } else {
                                    server::run_server(run_settings, quic_rx, capture_rx).await
                                }
                            } => Some(result),
                            _ = restart_rx.changed() => None,
                        };
                        match result {
                            Some(Ok(())) => log("role session ended"),
                            Some(Err(error)) => {
                                log(&format!("role session stopped: {error:#}"));
                                ipc::error(format!("{error:#}"));
                            }
                            None => log("role restart requested"),
                        }
                        if logon_client && session::client_was_ready() {
                            log("logon client replaced, exiting");
                            std::process::exit(0);
                        }
                        if !client {
                            capture::release_remote();
                            ipc::server_state(0, 0);
                        }
                        match settings::load_settings(&path) {
                            Ok(next) => settings = logon_settings(next, logon_client),
                            Err(error) => log(&format!("settings reload failed: {error:#}")),
                        }
                        if settings.client() && !client {
                            capture::stop();
                        }
                        tokio::time::sleep(std::time::Duration::from_millis(300)).await;
                    }
                    });
                });
            }
        }

        let mut message: MSG = zeroed();
        while GetMessageW(&mut message, null_mut(), 0, 0) > 0 {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
        remove_tray(&mut state);
        CloseHandle(mutex);
        log("agent stopped");
    }
}
