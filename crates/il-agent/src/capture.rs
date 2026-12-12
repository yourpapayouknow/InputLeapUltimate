use anyhow::{anyhow, Result};
use std::collections::HashSet;
use std::mem::zeroed;
use std::ptr::null_mut;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, OnceLock};
use std::time::Duration;
use tokio::sync::broadcast;
use windows_sys::Win32::Foundation::{LPARAM, LRESULT, POINT, WPARAM};
use windows_sys::Win32::System::Threading::GetCurrentThreadId;
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{GetKeyState, VK_CAPITAL};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    CallNextHookEx, GetCursorPos, GetMessageW, PostThreadMessageW, SetCursorPos, SetWindowsHookExW,
    UnhookWindowsHookEx, KBDLLHOOKSTRUCT, MSG, MSLLHOOKSTRUCT, WH_KEYBOARD_LL, WH_MOUSE_LL,
    WM_KEYDOWN, WM_KEYUP, WM_LBUTTONDOWN, WM_LBUTTONUP, WM_MBUTTONDOWN, WM_MBUTTONUP,
    WM_MOUSEHWHEEL, WM_MOUSEMOVE, WM_MOUSEWHEEL, WM_QUIT, WM_RBUTTONDOWN, WM_RBUTTONUP,
    WM_SYSKEYDOWN, WM_SYSKEYUP, WM_XBUTTONDOWN, WM_XBUTTONUP,
};

const LLKHF_INJECTED: u32 = 0x10;
const LLMHF_INJECTED: u32 = 0x01;

// Acceptance hook: %LOCALAPPDATA%\InputLeap\accept-injected.flag lets the test harness
// drive the capture pipeline with synthetic input. Never present in production.
static ALLOW_INJECTED: AtomicBool = AtomicBool::new(false);

// Registered hotkey chords (mods, vk); while remote, the final key of a chord is
// passed through to the OS so RegisterHotKey fires instead of being forwarded/swallowed.
static HOTKEY_CHORDS: std::sync::Mutex<Vec<(u32, u32)>> = std::sync::Mutex::new(Vec::new());
static HOTKEY_HELD: std::sync::Mutex<Option<std::collections::HashSet<u16>>> =
    std::sync::Mutex::new(None);

pub fn set_hotkey_chords(chords: Vec<(u32, u32)>) {
    if let Ok(mut list) = HOTKEY_CHORDS.lock() {
        *list = chords;
    }
}

// RegisterHotKey modifiers: MOD_ALT 0x1, MOD_CONTROL 0x2, MOD_SHIFT 0x4, MOD_WIN 0x8.
// Capture mask bits in this codebase: Shift 0x2, Control 0x4, Alt 0x8, Super 0x10.
fn modifiers_match(registered: u32, mask: u16) -> bool {
    let ctrl = registered & 0x0002 != 0;
    let alt = registered & 0x0001 != 0;
    let shift = registered & 0x0004 != 0;
    let win = registered & 0x0008 != 0;
    ctrl == (mask & 0x0004 != 0)
        && alt == (mask & 0x0008 != 0)
        && shift == (mask & 0x0002 != 0)
        && win == (mask & 0x0010 != 0)
}

fn hotkey_final_key(vk: u16, mask: u16, down: bool) -> bool {
    let mut held = match HOTKEY_HELD.lock() {
        Ok(slot) => slot,
        Err(_) => return false,
    };
    if !down {
        return held.as_mut().map(|set| set.remove(&vk)).unwrap_or(false);
    }
    let chords = HOTKEY_CHORDS
        .lock()
        .map(|list| list.clone())
        .unwrap_or_default();
    let hit = chords
        .iter()
        .any(|(registered, key)| *key == vk as u32 && modifiers_match(*registered, mask));
    if hit {
        held.get_or_insert_with(std::collections::HashSet::new)
            .insert(vk);
    }
    hit
}

#[derive(Debug, Clone, Copy)]
pub enum CapturedEvent {
    MouseMove {
        x: i32,
        y: i32,
        mask: u16,
    },
    MouseRelative {
        dx: i32,
        dy: i32,
        mask: u16,
    },
    MouseButton {
        button: u8,
        down: bool,
    },
    Wheel {
        x: i16,
        y: i16,
    },
    Key {
        key: Option<u16>,
        mask: u16,
        down: bool,
        repeat: bool,
    },
}

struct MotionState {
    x: i32,
    y: i32,
    has_position: bool,
    on_screen: bool,
    mark: u32,
    received_mark: u32,
    warping: bool,
    warp_pending: AtomicBool,
    warp_x: i32,
    warp_y: i32,
}

struct CaptureState {
    sender: broadcast::Sender<CapturedEvent>,
    remote: AtomicBool,
    motion: Mutex<MotionState>,
    pressed: Mutex<HashSet<u16>>,
    modifier_mask: Mutex<u16>,
    thread_id: Mutex<u32>,
}

static STATE: OnceLock<CaptureState> = OnceLock::new();

fn log(message: &str) {
    crate::log(message);
}

pub fn start(sender: broadcast::Sender<CapturedEvent>) -> Result<()> {
    let allow_injected = std::env::var("LOCALAPPDATA")
        .map(|base| std::path::PathBuf::from(base).join("InputLeap").join("accept-injected.flag").exists())
        .unwrap_or(false);
    ALLOW_INJECTED.store(allow_injected, Ordering::Relaxed);
    if allow_injected {
        log("capture: injected input allowed (acceptance flag)");
    }
    if STATE.get().is_none() {
        let mut point: POINT = unsafe { zeroed() };
        unsafe { GetCursorPos(&mut point) };
        let state = CaptureState {
            sender,
            remote: AtomicBool::new(false),
            motion: Mutex::new(MotionState {
                x: point.x,
                y: point.y,
                has_position: true,
                on_screen: true,
                mark: 0,
                received_mark: 0,
                warping: false,
                warp_pending: AtomicBool::new(false),
                warp_x: point.x,
                warp_y: point.y,
            }),
            pressed: Mutex::new(HashSet::new()),
            modifier_mask: Mutex::new(caps_bit()),
            thread_id: Mutex::new(0),
        };
        STATE
            .set(state)
            .map_err(|_| anyhow!("capture already initialized"))?;
    }
    let state = STATE.get().unwrap();
    if *state.thread_id.lock().unwrap() != 0 {
        return Ok(());
    }
    std::thread::Builder::new()
        .name("inputleap-capture".into())
        .spawn(hook_thread)
        .map_err(|error| anyhow!("start capture thread: {error}"))?;
    std::thread::sleep(Duration::from_millis(80));
    Ok(())
}

pub fn stop() {
    let Some(state) = STATE.get() else { return };
    let thread_id = *state.thread_id.lock().unwrap();
    if thread_id != 0 {
        unsafe { PostThreadMessageW(thread_id, WM_QUIT, 0, 0) };
    }
    for _ in 0..50 {
        if *state.thread_id.lock().unwrap() == 0 {
            break;
        }
        std::thread::sleep(Duration::from_millis(10));
    }
}

pub fn set_remote(remote: bool) {
    if let Some(state) = STATE.get() {
        state.remote.store(remote, Ordering::SeqCst);
    }
}

pub fn release_remote() {
    let Some(state) = STATE.get() else { return };
    set_remote(false);
    state.pressed.lock().unwrap().clear();
    *state.modifier_mask.lock().unwrap() = caps_bit();
}

pub fn enter(x: i32, y: i32) {
    release_remote();
    let Some(state) = STATE.get() else { return };
    let mut motion = state.motion.lock().unwrap();
    if warp_locked(&mut motion, x, y) {
        motion.on_screen = true;
        motion.mark = motion.mark.wrapping_add(1);
        motion.received_mark = motion.mark;
    }
}

pub fn leave(center_x: i32, center_y: i32) {
    let Some(state) = STATE.get() else { return };
    set_remote(true);
    let mut motion = state.motion.lock().unwrap();
    if warp_locked(&mut motion, center_x, center_y) {
        motion.on_screen = false;
        motion.mark = motion.mark.wrapping_add(1);
        motion.received_mark = motion.mark;
    }
}

pub fn refresh_position() {
    let Some(state) = STATE.get() else { return };
    let mut point: POINT = unsafe { zeroed() };
    if unsafe { GetCursorPos(&mut point) } == 0 {
        return;
    }
    let mut motion = state.motion.lock().unwrap();
    motion.x = point.x;
    motion.y = point.y;
    motion.has_position = true;
    motion.on_screen = true;
    motion.warp_pending.store(false, Ordering::SeqCst);
    motion.mark = motion.mark.wrapping_add(1);
    motion.received_mark = motion.mark;
}

pub fn primary_center() -> (i32, i32) {
    let bounds = crate::input::DesktopBounds::current();
    (bounds.x + bounds.width / 2, bounds.y + bounds.height / 2)
}

fn warp_locked(motion: &mut MotionState, x: i32, y: i32) -> bool {
    motion.x = x;
    motion.y = y;
    motion.warp_x = x;
    motion.warp_y = y;
    motion.warp_pending.store(true, Ordering::SeqCst);
    motion.warping = true;
    let moved = unsafe { SetCursorPos(x, y) } != 0;
    std::thread::yield_now();
    motion.warping = false;
    if !moved {
        motion.warp_pending.store(false, Ordering::SeqCst);
    }
    moved
}

fn hook_thread() {
    if let Some(state) = STATE.get() {
        *state.thread_id.lock().unwrap() = unsafe { GetCurrentThreadId() };
    }
    let keyboard = unsafe { SetWindowsHookExW(WH_KEYBOARD_LL, Some(keyboard_proc), null_mut(), 0) };
    let mouse = unsafe { SetWindowsHookExW(WH_MOUSE_LL, Some(mouse_proc), null_mut(), 0) };
    if keyboard.is_null() || mouse.is_null() {
        log("capture: SetWindowsHookEx failed");
        if !keyboard.is_null() {
            unsafe { UnhookWindowsHookEx(keyboard) };
        }
        if !mouse.is_null() {
            unsafe { UnhookWindowsHookEx(mouse) };
        }
        if let Some(state) = STATE.get() {
            *state.thread_id.lock().unwrap() = 0;
        }
        return;
    }
    log("capture: low-level hooks installed");
    let mut message: MSG = unsafe { zeroed() };
    while unsafe { GetMessageW(&mut message, null_mut(), 0, 0) } > 0 {}
    unsafe {
        UnhookWindowsHookEx(mouse);
        UnhookWindowsHookEx(keyboard);
    }
    if let Some(state) = STATE.get() {
        *state.thread_id.lock().unwrap() = 0;
    }
}

fn caps_bit() -> u16 {
    unsafe {
        if (GetKeyState(VK_CAPITAL as i32) as u16) & 1 != 0 {
            0x0001
        } else {
            0
        }
    }
}

fn modifier_bit(vk: u16) -> u16 {
    match vk {
        0x10 | 0xA0 | 0xA1 => 0x0002,
        0x11 | 0xA2 | 0xA3 => 0x0004,
        0x12 | 0xA4 | 0xA5 => 0x0008,
        0x5B | 0x5C => 0x0010,
        _ => 0,
    }
}

fn update_modifier_mask(state: &CaptureState, vk: u16, down: bool, repeat: bool) -> u16 {
    let mut mask = state.modifier_mask.lock().unwrap();
    if vk == VK_CAPITAL && down && !repeat {
        *mask ^= 0x0001;
    }
    let bit = modifier_bit(vk);
    if down {
        *mask |= bit;
    } else {
        *mask &= !bit;
    }
    *mask
}

fn current_mask(state: &CaptureState) -> u16 {
    *state.modifier_mask.lock().unwrap()
}

unsafe extern "system" fn keyboard_proc(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    if code >= 0 {
        let Some(state) = STATE.get() else { return 0 };
        let key = &*(lparam as *const KBDLLHOOKSTRUCT);
        if key.flags & LLKHF_INJECTED == 0 || ALLOW_INJECTED.load(Ordering::Relaxed) {
            let down = matches!(wparam as u32, WM_KEYDOWN | WM_SYSKEYDOWN);
            let up = matches!(wparam as u32, WM_KEYUP | WM_SYSKEYUP);
            if down || up {
                let vk = key.vkCode as u16;
                if state.remote.load(Ordering::SeqCst)
                    && hotkey_final_key(vk, *state.modifier_mask.lock().unwrap(), down)
                {
                    return CallNextHookEx(null_mut(), code, wparam, lparam);
                }
                let repeat = if down {
                    !state.pressed.lock().unwrap().insert(vk)
                } else {
                    state.pressed.lock().unwrap().remove(&vk);
                    false
                };
                let mask = update_modifier_mask(state, vk, down, repeat);
                let _ = state.sender.send(CapturedEvent::Key {
                    key: crate::input::vk_to_key_id(vk),
                    mask,
                    down,
                    repeat,
                });
                if state.remote.load(Ordering::SeqCst) {
                    return 1;
                }
            }
        }
    }
    CallNextHookEx(null_mut(), code, wparam, lparam)
}

unsafe extern "system" fn mouse_proc(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    if code >= 0 {
        let Some(state) = STATE.get() else { return 0 };
        let mouse = &*(lparam as *const MSLLHOOKSTRUCT);
        if mouse.flags & LLMHF_INJECTED == 0 || ALLOW_INJECTED.load(Ordering::Relaxed) {
            let message = wparam as u32;
            let remote = state.remote.load(Ordering::SeqCst);
            match message {
                WM_MOUSEMOVE => {
                    let mut motion = state.motion.lock().unwrap();
                    if motion.warp_pending.load(Ordering::SeqCst)
                        && mouse.pt.x == motion.warp_x
                        && mouse.pt.y == motion.warp_y
                    {
                        motion.warp_pending.store(false, Ordering::SeqCst);
                        return if motion.on_screen {
                            CallNextHookEx(null_mut(), code, wparam, lparam)
                        } else {
                            1
                        };
                    }
                    let (kind, x, y) = motion_move(&mut motion, mouse.pt.x, mouse.pt.y);
                    drop(motion);
                    match kind {
                        MotionKind::Ignored => {}
                        MotionKind::Primary => {
                            let _ = state.sender.send(CapturedEvent::MouseMove {
                                x,
                                y,
                                mask: current_mask(state),
                            });
                        }
                        MotionKind::Secondary => {
                            let _ = state.sender.send(CapturedEvent::MouseRelative {
                                dx: x,
                                dy: y,
                                mask: current_mask(state),
                            });
                        }
                    }
                    if remote || kind == MotionKind::Secondary {
                        return 1;
                    }
                }
                WM_LBUTTONDOWN | WM_LBUTTONUP | WM_RBUTTONDOWN | WM_RBUTTONUP | WM_MBUTTONDOWN
                | WM_MBUTTONUP | WM_XBUTTONDOWN | WM_XBUTTONUP | WM_MOUSEWHEEL | WM_MOUSEHWHEEL => {
                    if let Some(event) = pointer_event(message, mouse.mouseData) {
                        let _ = state.sender.send(event);
                    }
                    if remote {
                        return 1;
                    }
                }
                _ => {}
            }
        }
    }
    CallNextHookEx(null_mut(), code, wparam, lparam)
}

#[derive(PartialEq, Eq, Clone, Copy)]
enum MotionKind {
    Ignored,
    Primary,
    Secondary,
}

fn motion_move(motion: &mut MotionState, x: i32, y: i32) -> (MotionKind, i32, i32) {
    if !motion.has_position {
        motion.x = x;
        motion.y = y;
        motion.has_position = true;
        return (MotionKind::Ignored, 0, 0);
    }
    let dx = x - motion.x;
    let dy = y - motion.y;
    if motion.warping || motion.mark != motion.received_mark || (dx == 0 && dy == 0) {
        return (MotionKind::Ignored, 0, 0);
    }
    motion.x = x;
    motion.y = y;
    if motion.on_screen {
        (MotionKind::Primary, x, y)
    } else {
        (MotionKind::Secondary, dx, dy)
    }
}

fn pointer_event(message: u32, data: u32) -> Option<CapturedEvent> {
    match message {
        WM_LBUTTONDOWN => Some(CapturedEvent::MouseButton {
            button: 1,
            down: true,
        }),
        WM_LBUTTONUP => Some(CapturedEvent::MouseButton {
            button: 1,
            down: false,
        }),
        WM_RBUTTONDOWN => Some(CapturedEvent::MouseButton {
            button: 2,
            down: true,
        }),
        WM_RBUTTONUP => Some(CapturedEvent::MouseButton {
            button: 2,
            down: false,
        }),
        WM_MBUTTONDOWN => Some(CapturedEvent::MouseButton {
            button: 3,
            down: true,
        }),
        WM_MBUTTONUP => Some(CapturedEvent::MouseButton {
            button: 3,
            down: false,
        }),
        WM_XBUTTONDOWN => Some(CapturedEvent::MouseButton {
            button: if (data >> 16) & 0xffff == 1 { 4 } else { 5 },
            down: true,
        }),
        WM_XBUTTONUP => Some(CapturedEvent::MouseButton {
            button: if (data >> 16) & 0xffff == 1 { 4 } else { 5 },
            down: false,
        }),
        WM_MOUSEWHEEL => Some(CapturedEvent::Wheel {
            x: 0,
            y: ((data >> 16) as u16) as i16,
        }),
        WM_MOUSEHWHEEL => Some(CapturedEvent::Wheel {
            x: ((data >> 16) as u16) as i16,
            y: 0,
        }),
        _ => None,
    }
}
