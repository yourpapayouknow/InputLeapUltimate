use il_proto::Message;
use std::collections::HashSet;
use std::mem::zeroed;
use std::sync::atomic::{AtomicBool, Ordering};
use windows_sys::Win32::UI::HiDpi::GetDpiForSystem;
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{
    SendInput, INPUT, INPUT_0, INPUT_KEYBOARD, INPUT_MOUSE, KEYBDINPUT, KEYEVENTF_KEYUP,
    MOUSEEVENTF_ABSOLUTE, MOUSEEVENTF_HWHEEL, MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP,
    MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP, MOUSEEVENTF_MOVE, MOUSEEVENTF_RIGHTDOWN,
    MOUSEEVENTF_RIGHTUP, MOUSEEVENTF_VIRTUALDESK, MOUSEEVENTF_WHEEL, MOUSEEVENTF_XDOWN,
    MOUSEEVENTF_XUP, MOUSEINPUT,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    GetAncestor, GetCursorPos, GetSystemMetrics, SetForegroundWindow, WindowFromPoint, GA_ROOT,
    SM_CMONITORS, SM_CXVIRTUALSCREEN, SM_CYVIRTUALSCREEN, SM_XVIRTUALSCREEN, SM_YVIRTUALSCREEN,
};

const VK_LSHIFT: u16 = 0xA0;
const VK_LCONTROL: u16 = 0xA2;
const VK_LMENU: u16 = 0xA4;
const VK_LWIN: u16 = 0x5B;
const VK_CAPITAL: u16 = 0x14;

// Used when input returns to this machine: grab the window under the cursor unless the
// "Don't take foreground window" option is enabled (mirrors win32KeepForeground).
pub fn grab_foreground_under_cursor() {
    unsafe {
        let mut point = zeroed();
        if GetCursorPos(&mut point) == 0 {
            return;
        }
        let hwnd = WindowFromPoint(point);
        if hwnd.is_null() {
            return;
        }
        let root = GetAncestor(hwnd, GA_ROOT);
        let target = if root.is_null() { hwnd } else { root };
        let _ = SetForegroundWindow(target);
    }
}

#[derive(Debug, Clone, Copy)]
pub struct DesktopBounds {
    pub x: i32,
    pub y: i32,
    pub width: i32,
    pub height: i32,
}

impl DesktopBounds {
    pub fn current() -> Self {
        unsafe {
            Self {
                x: GetSystemMetrics(SM_XVIRTUALSCREEN),
                y: GetSystemMetrics(SM_YVIRTUALSCREEN),
                width: GetSystemMetrics(SM_CXVIRTUALSCREEN).max(1),
                height: GetSystemMetrics(SM_CYVIRTUALSCREEN).max(1),
            }
        }
    }

    pub fn current_dpi() -> u32 {
        unsafe {
            if GetSystemMetrics(SM_CMONITORS) == 1 {
                let dpi = GetDpiForSystem();
                if dpi > 0 {
                    dpi
                } else {
                    96
                }
            } else {
                96
            }
        }
    }

    pub fn protocol_size(&self, _dpi: u32) -> (u16, u16) {
        (
            self.width.clamp(1, u16::MAX as i32) as u16,
            self.height.clamp(1, u16::MAX as i32) as u16,
        )
    }

    pub fn protocol_to_physical(&self, x: u16, y: u16, _dpi: u32) -> (i32, i32) {
        (
            (self.x + x as i32).clamp(self.x, self.x + self.width - 1),
            (self.y + y as i32).clamp(self.y, self.y + self.height - 1),
        )
    }
}

static DISPLAY_DIRTY: AtomicBool = AtomicBool::new(false);

pub fn mark_display_changed() {
    DISPLAY_DIRTY.store(true, Ordering::SeqCst);
}

pub fn take_display_change() -> bool {
    DISPLAY_DIRTY.swap(false, Ordering::SeqCst)
}

fn key_event(vk: u16, up: bool) {
    unsafe {
        let mut input: INPUT = zeroed();
        input.r#type = INPUT_KEYBOARD;
        input.Anonymous = INPUT_0 {
            ki: KEYBDINPUT {
                wVk: vk,
                wScan: 0,
                dwFlags: if up { KEYEVENTF_KEYUP } else { 0 },
                time: 0,
                dwExtraInfo: 0,
            },
        };
        if SendInput(1, &input, std::mem::size_of::<INPUT>() as i32) == 0 {
            SEND_FAILURES.fetch_add(1, std::sync::atomic::Ordering::SeqCst);
        }
    }
}

fn mouse_event(flags: u32, dx: i32, dy: i32, data: u32) {
    unsafe {
        let mut input: INPUT = zeroed();
        input.r#type = INPUT_MOUSE;
        input.Anonymous = INPUT_0 {
            mi: MOUSEINPUT {
                dx,
                dy,
                mouseData: data,
                dwFlags: flags,
                time: 0,
                dwExtraInfo: 0,
            },
        };
        if SendInput(1, &input, std::mem::size_of::<INPUT>() as i32) == 0 {
            SEND_FAILURES.fetch_add(1, std::sync::atomic::Ordering::SeqCst);
        }
    }
}

pub fn key_id_to_vk(key_id: u16) -> Option<u16> {
    if (key_id as u8).is_ascii_lowercase() {
        return Some((key_id as u8).to_ascii_uppercase() as u16);
    }
    if key_id >= b'A' as u16 && key_id <= b'Z' as u16
        || key_id >= b'0' as u16 && key_id <= b'9' as u16
    {
        return Some(key_id);
    }
    if (0xEFBE..=0xEFC9).contains(&key_id) {
        return Some(0x70 + key_id - 0xEFBE);
    }
    let vk = match key_id {
        0x0020 => 0x20,
        0xEF0D => 0x0D,
        0xEF1B => 0x1B,
        0xEF08 => 0x08,
        0xEF09 => 0x09,
        0xEF50 => 0x24,
        0xEF51 => 0x25,
        0xEF52 => 0x26,
        0xEF53 => 0x27,
        0xEF54 => 0x28,
        0xEF55 => 0x21,
        0xEF56 => 0x22,
        0xEF57 => 0x23,
        0xEF9F => 0x2E,
        0xEFE1 => 0xA0,
        0xEFE2 => 0xA1,
        0xEFE3 => 0xA2,
        0xEFE4 => 0xA3,
        0xEFE9 => 0xA4,
        0xEFEA => 0xA5,
        0xEFEB => 0x5B,
        0xEFEC => 0x5C,
        0x002D | 0x005F => 0xBD,
        0x003D | 0x002B => 0xBB,
        0x005B | 0x007B => 0xDB,
        0x005D | 0x007D => 0xDD,
        0x005C | 0x007C => 0xDC,
        0x003B | 0x003A => 0xBA,
        0x0027 | 0x0022 => 0xDE,
        0x002C | 0x003C => 0xBC,
        0x002E | 0x003E => 0xBE,
        0x002F | 0x003F => 0xBF,
        0x0060 | 0x007E => 0xC0,
        _ => 0,
    };
    if vk == 0 {
        None
    } else {
        Some(vk)
    }
}

pub fn vk_to_key_id(vk: u16) -> Option<u16> {
    if (b'A' as u16..=b'Z' as u16).contains(&vk) {
        return Some(vk + (b'a' - b'A') as u16);
    }
    if (b'0' as u16..=b'9' as u16).contains(&vk) {
        return Some(vk);
    }
    if (0x70..=0x7B).contains(&vk) {
        return Some(0xEFBE + vk - 0x70);
    }
    let key_id = match vk {
        0x20 => 0x0020,
        0x0D => 0xEF0D,
        0x1B => 0xEF1B,
        0x08 => 0xEF08,
        0x09 => 0xEF09,
        0x24 => 0xEF50,
        0x25 => 0xEF51,
        0x26 => 0xEF52,
        0x27 => 0xEF53,
        0x28 => 0xEF54,
        0x21 => 0xEF55,
        0x22 => 0xEF56,
        0x23 => 0xEF57,
        0x2E => 0xEF9F,
        0x10 | 0xA0 => 0xEFE1,
        0xA1 => 0xEFE2,
        0x11 | 0xA2 => 0xEFE3,
        0xA3 => 0xEFE4,
        0x12 | 0xA4 => 0xEFE9,
        0xA5 => 0xEFEA,
        0x5B => 0xEFEB,
        0x5C => 0xEFEC,
        0xBD => 0x002D,
        0xBB => 0x003D,
        0xDB => 0x005B,
        0xDD => 0x005D,
        0xDC => 0x005C,
        0xBA => 0x003B,
        0xDE => 0x0027,
        0xBC => 0x002C,
        0xBE => 0x002E,
        0xBF => 0x002F,
        0xC0 => 0x0060,
        _ => 0,
    };
    if key_id == 0 {
        None
    } else {
        Some(key_id)
    }
}

static SEND_FAILURES: std::sync::atomic::AtomicU32 = std::sync::atomic::AtomicU32::new(0);

pub fn take_send_failures() -> u32 {
    SEND_FAILURES.swap(0, std::sync::atomic::Ordering::SeqCst)
}

pub struct InputInjector {
    pressed_modifiers: HashSet<u16>,
    pressed_keys: HashSet<u16>,
    pressed_buttons: HashSet<u8>,
    bounds: DesktopBounds,
    dpi: u32,
}

impl Default for InputInjector {
    fn default() -> Self {
        Self {
            pressed_modifiers: HashSet::new(),
            pressed_keys: HashSet::new(),
            pressed_buttons: HashSet::new(),
            bounds: DesktopBounds::current(),
            dpi: DesktopBounds::current_dpi(),
        }
    }
}

impl Drop for InputInjector {
    fn drop(&mut self) {
        self.release_all();
    }
}

impl InputInjector {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn refresh_display(&mut self) {
        self.bounds = DesktopBounds::current();
        self.dpi = DesktopBounds::current_dpi();
    }

    pub fn protocol_size(&self) -> (u16, u16) {
        self.bounds.protocol_size(self.dpi)
    }

    fn modifier_keys(mask: u16) -> Vec<(u16, u16)> {
        let mut keys = Vec::new();
        if mask & 0x0002 != 0 {
            keys.push((0x0002, VK_LSHIFT));
        }
        if mask & 0x0004 != 0 {
            keys.push((0x0004, VK_LCONTROL));
        }
        if mask & 0x0008 != 0 {
            keys.push((0x0008, VK_LMENU));
        }
        if mask & 0x0010 != 0 {
            keys.push((0x0010, VK_LWIN));
        }
        keys
    }

    pub fn set_modifier_mask(&mut self, mask: u16) {
        let wants_caps = mask & 0x0001 != 0;
        let caps_down = unsafe {
            windows_sys::Win32::UI::Input::KeyboardAndMouse::GetKeyState(VK_CAPITAL as i32) & 1 != 0
        };
        if wants_caps != caps_down {
            key_event(VK_CAPITAL, false);
            key_event(VK_CAPITAL, true);
        }
        let desired: HashSet<u16> = Self::modifier_keys(mask)
            .into_iter()
            .map(|(_, vk)| vk)
            .collect();
        let pressed = self.pressed_modifiers.clone();
        for vk in pressed.difference(&desired) {
            key_event(*vk, true);
            self.pressed_modifiers.remove(vk);
        }
        for vk in desired.difference(&pressed) {
            key_event(*vk, false);
            self.pressed_modifiers.insert(*vk);
        }
    }

    pub fn key_down(&mut self, key_id: u16, mask: u16) {
        self.set_modifier_mask(mask);
        if let Some(vk) = key_id_to_vk(key_id) {
            key_event(vk, false);
            self.pressed_keys.insert(vk);
            if matches!(vk, VK_LSHIFT | VK_LCONTROL | VK_LMENU | VK_LWIN) {
                self.pressed_modifiers.insert(vk);
            }
        }
    }

    pub fn key_up(&mut self, key_id: u16, mask: u16) {
        self.set_modifier_mask(mask);
        if let Some(vk) = key_id_to_vk(key_id) {
            key_event(vk, true);
            self.pressed_keys.remove(&vk);
            self.pressed_modifiers.remove(&vk);
        }
    }

    pub fn mouse_absolute(&self, x: u16, y: u16) {
        let bounds = self.bounds;
        let (px, py) = bounds.protocol_to_physical(x, y, self.dpi);
        let normalized_x =
            ((px - bounds.x) as i64 * 65535 / (bounds.width as i64 - 1).max(1)) as i32;
        let normalized_y =
            ((py - bounds.y) as i64 * 65535 / (bounds.height as i64 - 1).max(1)) as i32;
        mouse_event(
            MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
            normalized_x,
            normalized_y,
            0,
        );
    }

    pub fn mouse_relative(&self, dx: i16, dy: i16) {
        mouse_event(MOUSEEVENTF_MOVE, dx as i32, dy as i32, 0);
    }

    pub fn mouse_down(&mut self, button: u8) {
        let (flags, data) = match button {
            1 => (MOUSEEVENTF_LEFTDOWN, 0),
            2 => (MOUSEEVENTF_RIGHTDOWN, 0),
            3 => (MOUSEEVENTF_MIDDLEDOWN, 0),
            4 => (MOUSEEVENTF_XDOWN, 1),
            5 => (MOUSEEVENTF_XDOWN, 2),
            _ => return,
        };
        mouse_event(flags, 0, 0, data);
        self.pressed_buttons.insert(button);
    }

    pub fn mouse_up(&mut self, button: u8) {
        let (flags, data) = match button {
            1 => (MOUSEEVENTF_LEFTUP, 0),
            2 => (MOUSEEVENTF_RIGHTUP, 0),
            3 => (MOUSEEVENTF_MIDDLEUP, 0),
            4 => (MOUSEEVENTF_XUP, 1),
            5 => (MOUSEEVENTF_XUP, 2),
            _ => return,
        };
        mouse_event(flags, 0, 0, data);
        self.pressed_buttons.remove(&button);
    }

    pub fn wheel(&self, x_delta: i16, y_delta: i16) {
        if y_delta != 0 {
            mouse_event(MOUSEEVENTF_WHEEL, 0, 0, y_delta as i32 as u32);
        }
        if x_delta != 0 {
            mouse_event(MOUSEEVENTF_HWHEEL, 0, 0, x_delta as i32 as u32);
        }
    }

    pub fn release_all(&mut self) {
        let buttons: Vec<u8> = self.pressed_buttons.drain().collect();
        for button in buttons {
            self.mouse_up(button);
        }
        let keys: Vec<u16> = self.pressed_keys.drain().collect();
        for vk in keys {
            key_event(vk, true);
        }
        self.pressed_modifiers.clear();
    }

    pub fn apply(&mut self, message: &Message) {
        match message {
            Message::Enter { x, y, mask, .. } => {
                self.set_modifier_mask(*mask);
                self.mouse_absolute(*x, *y);
            }
            Message::Leave => self.release_all(),
            Message::KeyDown { key, mask, .. } => self.key_down(*key, *mask),
            Message::KeyRepeat { key, mask, .. } => self.key_down(*key, *mask),
            Message::KeyUp { key, mask, .. } => self.key_up(*key, *mask),
            Message::MouseMove { x, y } => self.mouse_absolute(*x, *y),
            Message::MouseRelative { dx, dy } => self.mouse_relative(*dx, *dy),
            Message::MouseDown { button } => self.mouse_down(*button),
            Message::MouseUp { button } => self.mouse_up(*button),
            Message::MouseWheel { x_delta, y_delta } => self.wheel(*x_delta, *y_delta),
            _ => {}
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn identity_mapping_at_96_dpi() {
        let bounds = DesktopBounds {
            x: 0,
            y: 0,
            width: 1920,
            height: 1080,
        };
        assert_eq!(bounds.protocol_size(96), (1920, 1080));
        assert_eq!(bounds.protocol_to_physical(0, 0, 96), (0, 0));
        assert_eq!(bounds.protocol_to_physical(1919, 1079, 96), (1919, 1079));
    }

    #[test]
    fn virtual_origin_offsets_are_applied() {
        let bounds = DesktopBounds {
            x: -1280,
            y: 0,
            width: 3840,
            height: 2160,
        };
        let (width, height) = bounds.protocol_size(96);
        assert_eq!((width, height), (3840, 2160));
        let (left, top) = bounds.protocol_to_physical(0, 0, 96);
        let (right, bottom) = bounds.protocol_to_physical(width - 1, height - 1, 96);
        assert_eq!((left, top), (-1280, 0));
        assert_eq!(right, bounds.x + bounds.width - 1);
        assert_eq!(bottom, bounds.y + bounds.height - 1);
    }

    #[test]
    fn protocol_size_clamps_absurd_dimensions() {
        let bounds = DesktopBounds {
            x: 0,
            y: 0,
            width: 100_000,
            height: 100_000,
        };
        assert_eq!(bounds.protocol_size(96), (u16::MAX, u16::MAX));
    }
}
