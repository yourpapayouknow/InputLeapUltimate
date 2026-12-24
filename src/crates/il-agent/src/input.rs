use il_proto::Message;
use std::collections::HashSet;
use std::mem::zeroed;
use std::sync::atomic::{AtomicBool, Ordering};
use windows_sys::Win32::Foundation::{BOOL, LPARAM, RECT, TRUE};
use windows_sys::Win32::Graphics::Gdi::{
    EnumDisplayMonitors, GetMonitorInfoW, HDC, HMONITOR, MONITORINFO,
};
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

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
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

/* 多显示器逻辑布局：把物理显示器按行列切分映射到协议包围盒的对应单元。
 * 相邻列/行等比例分得协议轴区间，每块屏独立拉伸填满自己的逻辑单元，
 * 避免不同高度并排时的包围盒空白区变成不可达死区。 */
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ScreenCell {
    pub logical_x: i32,
    pub logical_y: i32,
    pub logical_w: i32,
    pub logical_h: i32,
    pub physical_x: i32,
    pub physical_y: i32,
    pub physical_w: i32,
    pub physical_h: i32,
}

#[derive(Debug, Clone)]
pub struct DisplayLayout {
    pub bounds: DesktopBounds,
    pub cells: Vec<ScreenCell>,
}

impl DisplayLayout {
    pub fn single(bounds: DesktopBounds) -> Self {
        let width = bounds.width.max(1);
        let height = bounds.height.max(1);
        Self {
            bounds,
            cells: vec![ScreenCell {
                logical_x: 0,
                logical_y: 0,
                logical_w: width,
                logical_h: height,
                physical_x: bounds.x,
                physical_y: bounds.y,
                physical_w: width,
                physical_h: height,
            }],
        }
    }

    /* 枚举当前物理显示器矩形并构造列/行切分后的逻辑单元。 */
    pub fn current(bounds: DesktopBounds) -> Self {
        let mut rects: Vec<(i32, i32, i32, i32)> = Vec::new();
        unsafe extern "system" fn callback(
            monitor: HMONITOR,
            _dc: HDC,
            _rect: *mut RECT,
            data: LPARAM,
        ) -> BOOL {
            let list = &mut *(data as *mut Vec<(i32, i32, i32, i32)>);
            let mut info: MONITORINFO = zeroed();
            info.cbSize = std::mem::size_of::<MONITORINFO>() as u32;
            if GetMonitorInfoW(monitor, &mut info) != 0 {
                let r = info.rcMonitor;
                let width = (r.right - r.left).max(1);
                let height = (r.bottom - r.top).max(1);
                list.push((r.left, r.top, width, height));
            }
            TRUE
        }
        let _ = unsafe {
            EnumDisplayMonitors(
                std::ptr::null_mut(),
                std::ptr::null(),
                Some(callback),
                &mut rects as *mut Vec<(i32, i32, i32, i32)> as LPARAM,
            )
        };
        rects.retain(|(x, y, w, h)| {
            *w > 0
                && *h > 0
                && *x < bounds.x + bounds.width
                && *y < bounds.y + bounds.height
                && *x + *w > bounds.x
                && *y + *h > bounds.y
        });
        if rects.len() <= 1 {
            return Self::single(bounds);
        }
        Self::build(bounds, &rects)
    }

    /* 行/列聚类：x 区间重叠的屏归为一列，y 区间重叠的屏归为一行。 */
    fn build(bounds: DesktopBounds, rects: &[(i32, i32, i32, i32)]) -> Self {
        let mut columns: Vec<(i32, i32, i32)> = Vec::new(); // (left, right, width)
        for &(x, _, w, _) in rects {
            let right = x + w;
            if let Some(column) = columns
                .iter_mut()
                .find(|(left, r, _)| x < *r && right > *left)
            {
                column.0 = column.0.min(x);
                column.1 = column.1.max(right);
                column.2 = column.2.max(w);
            } else {
                columns.push((x, right, w));
            }
        }
        columns.sort_by_key(|column| column.0);
        let mut rows: Vec<(i32, i32, i32)> = Vec::new(); // (top, bottom, height)
        for &(_, y, _, h) in rects {
            let bottom = y + h;
            if let Some(row) = rows
                .iter_mut()
                .find(|(top, b, _)| y < *b && bottom > *top)
            {
                row.0 = row.0.min(y);
                row.1 = row.1.max(bottom);
                row.2 = row.2.max(h);
            } else {
                rows.push((y, bottom, h));
            }
        }
        rows.sort_by_key(|row| row.0);
        let column_ranges = split_axis(columns.iter().map(|c| c.2).collect(), bounds.width);
        let row_ranges = split_axis(rows.iter().map(|r| r.2).collect(), bounds.height);
        let mut cells = Vec::with_capacity(rects.len());
        for &(x, y, w, h) in rects {
            let column = columns
                .iter()
                .position(|(left, right, _)| x < *right && x + w > *left)
                .unwrap_or(0);
            let row = rows
                .iter()
                .position(|(top, bottom, _)| y < *bottom && y + h > *top)
                .unwrap_or(0);
            let (lx, lw) = column_ranges[column];
            let (ly, lh) = row_ranges[row];
            cells.push(ScreenCell {
                logical_x: lx,
                logical_y: ly,
                logical_w: lw.max(1),
                logical_h: lh.max(1),
                physical_x: x,
                physical_y: y,
                physical_w: w.max(1),
                physical_h: h.max(1),
            });
        }
        Self { bounds, cells }
    }

    pub fn size(&self) -> (u16, u16) {
        (
            self.bounds.width.clamp(1, u16::MAX as i32) as u16,
            self.bounds.height.clamp(1, u16::MAX as i32) as u16,
        )
    }

    /* 协议坐标（相对虚拟桌面左上角）映射到物理屏幕像素。 */
    pub fn protocol_to_physical(&self, x: u16, y: u16) -> (i32, i32) {
        let max_x = self.bounds.width.max(1) - 1;
        let max_y = self.bounds.height.max(1) - 1;
        let x = (x as i32).clamp(0, max_x);
        let y = (y as i32).clamp(0, max_y);
        let cell = self
            .cells
            .iter()
            .find(|cell| {
                x >= cell.logical_x
                    && x < cell.logical_x + cell.logical_w
                    && y >= cell.logical_y
                    && y < cell.logical_y + cell.logical_h
            })
            .unwrap_or(&self.cells[0]);
        let local_x = (x - cell.logical_x).clamp(0, cell.logical_w - 1);
        let local_y = (y - cell.logical_y).clamp(0, cell.logical_h - 1);
        let physical_x = cell.physical_x
            + scale_axis(local_x, cell.logical_w, cell.physical_w);
        let physical_y = cell.physical_y
            + scale_axis(local_y, cell.logical_h, cell.physical_h);
        (
            physical_x.clamp(cell.physical_x, cell.physical_x + cell.physical_w - 1),
            physical_y.clamp(cell.physical_y, cell.physical_y + cell.physical_h - 1),
        )
    }

    #[cfg(test)]
    pub fn contains(&self, x: i32, y: i32) -> bool {
        self.cells.iter().any(|cell| {
            x >= cell.logical_x
                && x < cell.logical_x + cell.logical_w
                && y >= cell.logical_y
                && y < cell.logical_y + cell.logical_h
        })
    }
}

fn scale_axis(local: i32, logical: i32, physical: i32) -> i32 {
    if logical <= 1 {
        return 0;
    }
    let scaled = local as i64 * (physical as i64 - 1) / (logical as i64 - 1);
    scaled.clamp(0, physical as i64 - 1) as i32
}

/* 各列/行按物理尺寸比例切分协议轴 [0, total)，末段贴齐 total。 */
fn split_axis(sizes: Vec<i32>, total: i32) -> Vec<(i32, i32)> {
    let count = sizes.len().max(1);
    let total = total.max(1);
    let sum: i64 = sizes.iter().map(|size| (*size).max(1) as i64).sum::<i64>().max(1);
    let mut ranges = Vec::with_capacity(count);
    let mut cursor = 0i64;
    for index in 0..count {
        let next = if index + 1 == count {
            total as i64
        } else {
            let weight = sizes.get(index).copied().unwrap_or(1).max(1) as i64;
            cursor + (total as i64) * weight / sum
        };
        let start = cursor.clamp(0, total as i64 - 1) as i32;
        let end = next.clamp(start as i64 + 1, total as i64) as i32;
        ranges.push((start, end - start));
        cursor = next;
    }
    ranges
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
    layout: DisplayLayout,
    dpi: u32,
}

impl Default for InputInjector {
    fn default() -> Self {
        let bounds = DesktopBounds::current();
        Self {
            pressed_modifiers: HashSet::new(),
            pressed_keys: HashSet::new(),
            pressed_buttons: HashSet::new(),
            bounds,
            layout: DisplayLayout::current(bounds),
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
        self.layout = DisplayLayout::current(self.bounds);
        self.dpi = DesktopBounds::current_dpi();
    }

    pub fn protocol_size(&self) -> (u16, u16) {
        self.layout.size()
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
        let (px, py) = self.layout.protocol_to_physical(x, y);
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

    /* 不同高度横向并排：底部空白由右屏纵向拉伸填满，右屏底边就是协议底边。 */
    #[test]
    fn mixed_height_side_by_side_maps_bottom_to_each_screen_bottom() {
        let bounds = DesktopBounds {
            x: -2732,
            y: -235,
            width: 6172,
            height: 2048,
        };
        let layout = DisplayLayout::build(
            bounds,
            &[(-2732, -235, 2732, 2048), (0, 0, 3440, 1440)],
        );
        assert_eq!(layout.size(), (6172, 2048));
        assert_eq!(layout.protocol_to_physical(0, 2047), (-2732, 1812));
        assert_eq!(layout.protocol_to_physical(6171, 2047), (3439, 1439));
        assert_eq!(layout.protocol_to_physical(2732, 2047), (0, 1439));
        assert_eq!(layout.protocol_to_physical(6171, 0), (3439, 0));
        assert!(layout.contains(3086, 2047));
    }

    /* 上下并排：按行切分，左右边缘贴齐各自屏幕的物理左右边。 */
    #[test]
    fn stacked_screens_split_rows() {
        let bounds = DesktopBounds {
            x: 0,
            y: 0,
            width: 2560,
            height: 3240,
        };
        let layout = DisplayLayout::build(
            bounds,
            &[(0, 0, 1920, 1080), (0, 1080, 2560, 2160)],
        );
        assert_eq!(layout.protocol_to_physical(2559, 0), (1919, 0));
        assert_eq!(layout.protocol_to_physical(2559, 3239), (2559, 3239));
        assert_eq!(layout.protocol_to_physical(0, 1080), (0, 1080));
    }

    #[test]
    fn single_screen_layout_matches_identity() {
        let bounds = DesktopBounds {
            x: -1280,
            y: 0,
            width: 3840,
            height: 2160,
        };
        let layout = DisplayLayout::single(bounds);
        assert_eq!(layout.protocol_to_physical(0, 0), (-1280, 0));
        assert_eq!(layout.protocol_to_physical(3839, 2159), (2559, 2159));
    }
}
