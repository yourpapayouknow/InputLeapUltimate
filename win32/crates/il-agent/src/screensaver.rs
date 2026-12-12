use std::mem::{size_of, zeroed};

use windows_sys::Win32::UI::Input::KeyboardAndMouse::{GetLastInputInfo, LASTINPUTINFO};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    DefWindowProcW, FindWindowW, GetForegroundWindow, PostMessageW, SystemParametersInfoW,
    SPI_GETSCREENSAVEACTIVE, SPI_GETSCREENSAVETIMEOUT, SPI_SETSCREENSAVEACTIVE, SPIF_SENDCHANGE,
    WM_CLOSE, WM_SYSCOMMAND,
};

const SC_SCREENSAVE: u32 = 0xF140;

use windows_sys::Win32::System::SystemInformation::GetTickCount64;

const fn spi(action: u32) -> u32 {
    action
}

pub fn active() -> bool {
    unsafe {
        let mut enabled: i32 = 0;
        if SystemParametersInfoW(
            spi(SPI_GETSCREENSAVEACTIVE),
            0,
            &mut enabled as *mut _ as *mut _,
            0,
        ) == 0
            || enabled == 0
        {
            return false;
        }
        let mut timeout: i32 = 0;
        if SystemParametersInfoW(
            spi(SPI_GETSCREENSAVETIMEOUT),
            0,
            &mut timeout as *mut _ as *mut _,
            0,
        ) == 0
            || timeout <= 0
        {
            return false;
        }
        let mut info: LASTINPUTINFO = zeroed();
        info.cbSize = size_of::<LASTINPUTINFO>() as u32;
        if GetLastInputInfo(&mut info) == 0 {
            return false;
        }
        let idle = GetTickCount64().saturating_sub(info.dwTime as u64);
        idle >= timeout as u64 * 1000
    }
}

pub fn activate() {
    unsafe {
        let hwnd = GetForegroundWindow();
        if hwnd.is_null() {
            DefWindowProcW(
                std::ptr::null_mut(),
                WM_SYSCOMMAND,
                SC_SCREENSAVE as usize,
                0,
            );
        } else {
            PostMessageW(hwnd, WM_SYSCOMMAND, SC_SCREENSAVE as usize, 0);
        }
    }
}

pub fn deactivate() {
    unsafe {
        for class in ["WindowsScreenSaverClass", "Default Screen Saver"] {
            let name: Vec<u16> = class.encode_utf16().chain(std::iter::once(0)).collect();
            let hwnd = FindWindowW(name.as_ptr(), std::ptr::null());
            if !hwnd.is_null() {
                PostMessageW(hwnd, WM_CLOSE, 0, 0);
            }
        }
        // Restart the idle timer so the local screen saver does not fire again immediately.
        let mut enabled: i32 = 0;
        SystemParametersInfoW(
            spi(SPI_GETSCREENSAVEACTIVE),
            0,
            &mut enabled as *mut _ as *mut _,
            0,
        );
        let flipped = if enabled != 0 { 0usize } else { 1usize };
        SystemParametersInfoW(spi(SPI_SETSCREENSAVEACTIVE), flipped as u32, std::ptr::null_mut(), SPIF_SENDCHANGE);
        SystemParametersInfoW(
            spi(SPI_SETSCREENSAVEACTIVE),
            enabled as usize as u32,
            std::ptr::null_mut(),
            SPIF_SENDCHANGE,
        );
    }
}
