use anyhow::{anyhow, Result};
use il_proto::{
    ClipboardImage, ClipboardSnapshot, FileClipboardArchiveFormat, FileClipboardItem,
    FileClipboardItemKind, FileClipboardOffer,
};
use std::collections::HashMap;
use std::ffi::OsStr;
use std::os::windows::ffi::OsStrExt;
use std::path::{Path, PathBuf};
use std::ptr::null_mut;
use uuid::Uuid;
use windows_sys::Win32::Foundation::HANDLE;
use windows_sys::Win32::System::DataExchange::{
    CloseClipboard, EmptyClipboard, GetClipboardData, GetClipboardOwner,
    GetClipboardSequenceNumber, IsClipboardFormatAvailable, OpenClipboard,
    RegisterClipboardFormatW, SetClipboardData,
};
use windows_sys::Win32::UI::WindowsAndMessaging::IsHungAppWindow;
use windows_sys::Win32::System::Memory::{
    GlobalAlloc, GlobalLock, GlobalSize, GlobalUnlock, GMEM_MOVEABLE,
};
use windows_sys::Win32::Graphics::Gdi::{
    CreateCompatibleDC, DeleteDC, GetDIBits, GetObjectW, BITMAP, BITMAPINFO, BI_RGB,
    DIB_RGB_COLORS, HBITMAP,
};
use windows_sys::Win32::UI::Shell::DragQueryFileW;

const CF_TEXT_UNICODE: u32 = 13;
const CF_DIB: u32 = 8;
const CF_HDROP: u32 = 15;
const MAXIMUM_FILE_SIZE: u64 = 256 * 1024 * 1024;

#[derive(Debug, Clone)]
pub struct LocalFileOffer {
    pub offer: FileClipboardOffer,
    pub paths: HashMap<Uuid, PathBuf>,
}

#[derive(Debug, Clone)]
pub struct LocalClipboard {
    pub snapshot: ClipboardSnapshot,
    pub files: Option<LocalFileOffer>,
}

pub struct ClipboardMonitor {
    last_sequence: u32,
    ignore_sequence: Option<u32>,
    png_format: u32,
    failed_sequence: u32,
    failed_count: u32,
}

fn clipboard_owner_hung() -> bool {
    unsafe {
        let owner = GetClipboardOwner();
        !owner.is_null() && IsHungAppWindow(owner) != 0
    }
}

impl ClipboardMonitor {
    pub fn new() -> Self {
        let png = unsafe { RegisterClipboardFormatW(wide("PNG").as_ptr()) };
        Self {
            last_sequence: unsafe { GetClipboardSequenceNumber() },
            ignore_sequence: None,
            png_format: png,
            failed_sequence: 0,
            failed_count: 0,
        }
    }

    pub fn poll(&mut self) -> Option<LocalClipboard> {
        let sequence = unsafe { GetClipboardSequenceNumber() };
        if let Some(ignore) = self.ignore_sequence {
            if sequence == ignore {
                self.ignore_sequence = None;
                self.last_sequence = sequence;
                return None;
            }
        }
        if sequence == self.last_sequence {
            return None;
        }
        if self.failed_sequence == sequence && self.failed_count >= 5 {
            return None;
        }
        /* 剪贴板属主进程挂起时（延迟渲染场景）不读：避免持有剪贴板句柄把自己和其他程序的粘贴一起卡死。 */
        if clipboard_owner_hung() {
            if self.failed_sequence == sequence {
                self.failed_count += 1;
            } else {
                self.failed_sequence = sequence;
                self.failed_count = 1;
            }
            return None;
        }
        match read_clipboard(self.png_format) {
            Ok(value) => {
                self.last_sequence = sequence;
                self.failed_sequence = 0;
                self.failed_count = 0;
                value
            }
            Err(error) => {
                /* 失败不推进 last_sequence：下次轮询重试，最多 5 次后跳过，防止卡死的属主拖垮循环。 */
                if self.failed_sequence == sequence {
                    self.failed_count += 1;
                } else {
                    self.failed_sequence = sequence;
                    self.failed_count = 1;
                }
                if self.failed_count == 1 {
                    crate::log(&format!("clipboard read failed: {error:#}"));
                }
                if self.failed_count >= 5 {
                    self.last_sequence = sequence;
                    crate::log("clipboard read skipped after retries");
                }
                None
            }
        }
    }

    pub fn png_format(&self) -> u32 {
        self.png_format
    }

    pub fn force_refresh(&mut self) {
        self.last_sequence = unsafe { GetClipboardSequenceNumber() }.wrapping_sub(1);
    }

    pub fn mark_remote_write(&mut self) {
        self.last_sequence = unsafe { GetClipboardSequenceNumber() };
        self.ignore_sequence = Some(self.last_sequence);
    }
}

fn wide(value: &str) -> Vec<u16> {
    OsStr::new(value).encode_wide().chain(Some(0)).collect()
}

fn open_clipboard() -> Result<()> {
    for _ in 0..10 {
        if unsafe { OpenClipboard(null_mut()) } != 0 {
            return Ok(());
        }
        std::thread::sleep(std::time::Duration::from_millis(10));
    }
    Err(anyhow!("OpenClipboard failed"))
}

fn read_text() -> Option<String> {
    unsafe {
        let handle = GetClipboardData(CF_TEXT_UNICODE);
        if handle.is_null() {
            return None;
        }
        let pointer = GlobalLock(handle) as *const u16;
        if pointer.is_null() {
            return None;
        }
        let mut length = 0usize;
        while *pointer.add(length) != 0 {
            length += 1;
        }
        let slice = std::slice::from_raw_parts(pointer, length);
        let text = String::from_utf16(slice).ok();
        GlobalUnlock(handle);
        text
    }
}

fn read_bytes(format: u32) -> Option<Vec<u8>> {
    unsafe {
        let handle = GetClipboardData(format);
        if handle.is_null() {
            return None;
        }
        let size = GlobalSize(handle);
        if size == 0 {
            return None;
        }
        let pointer = GlobalLock(handle) as *const u8;
        if pointer.is_null() {
            return None;
        }
        let data = std::slice::from_raw_parts(pointer, size).to_vec();
        GlobalUnlock(handle);
        Some(data)
    }
}

fn dib_to_rgba(data: &[u8]) -> Option<(u32, u32, Vec<u8>)> {
    if data.len() < 40 {
        return None;
    }
    let header = u32::from_le_bytes(data[0..4].try_into().ok()?) as usize;
    if header < 40 {
        return None;
    }
    let width = i32::from_le_bytes(data[4..8].try_into().ok()?);
    let height_raw = i32::from_le_bytes(data[8..12].try_into().ok()?);
    let bit_count = u16::from_le_bytes(data[14..16].try_into().ok()?);
    let compression = u32::from_le_bytes(data[16..20].try_into().ok()?);
    if compression != 0 || width <= 0 || height_raw == 0 {
        return None;
    }
    if bit_count != 24 && bit_count != 32 {
        return None;
    }
    let height = height_raw.unsigned_abs() as usize;
    let width = width as usize;
    let bpp = (bit_count / 8) as usize;
    let stride = ((width * bpp + 3) / 4) * 4;
    if data.len() < header + stride * height {
        return None;
    }
    let pixels = &data[header..];
    let mut rgba = Vec::with_capacity(width * height * 4);
    let mut any_alpha = false;
    for row in 0..height {
        let source_row = if height_raw < 0 { row } else { height - 1 - row };
        let base = source_row * stride;
        for x in 0..width {
            let offset = base + x * bpp;
            let b = pixels[offset];
            let g = pixels[offset + 1];
            let r = pixels[offset + 2];
            let a = if bpp == 4 {
                let value = pixels[offset + 3];
                if value != 0 {
                    any_alpha = true;
                }
                value
            } else {
                255
            };
            rgba.extend_from_slice(&[r, g, b, a]);
        }
    }
    if bpp == 4 && !any_alpha {
        /* BI_RGB 32bpp 的 alpha 常被置 0，按全不透明处理。 */
        for pixel in rgba.chunks_exact_mut(4) {
            pixel[3] = 255;
        }
    }
    Some((width as u32, height as u32, rgba))
}

fn dib_to_png(data: &[u8]) -> Option<Vec<u8>> {
    let (width, height, rgba) = dib_to_rgba(data)?;
    let image = image::RgbaImage::from_raw(width, height, rgba)?;
    let mut png = Vec::new();
    image::DynamicImage::ImageRgba8(image)
        .write_to(&mut std::io::Cursor::new(&mut png), image::ImageFormat::Png)
        .ok()?;
    Some(png)
}

/* .NET 等程序把图片放成注册格式 "Bitmap"/"System.Drawing.Bitmap"（HBITMAP 延迟渲染），
 * 没有 CF_DIB/PNG。这里通过 GetDIBits 转成 PNG。 */
fn hbitmap_to_png(handle: isize) -> Option<Vec<u8>> {
    unsafe {
        let mut bitmap: BITMAP = std::mem::zeroed();
        if GetObjectW(
            handle as *mut _,
            std::mem::size_of::<BITMAP>() as i32,
            &mut bitmap as *mut _ as *mut _,
        ) == 0
        {
            return None;
        }
        let width = bitmap.bmWidth;
        let height = bitmap.bmHeight;
        if width <= 0 || height <= 0 {
            return None;
        }
        let mut info: BITMAPINFO = std::mem::zeroed();
        info.bmiHeader.biSize = std::mem::size_of_val(&info.bmiHeader) as u32;
        info.bmiHeader.biWidth = width;
        info.bmiHeader.biHeight = -height;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        info.bmiHeader.biCompression = BI_RGB;
        let mut buffer = vec![0u8; (width * height * 4) as usize];
        let dc = CreateCompatibleDC(std::ptr::null_mut());
        if dc.is_null() {
            return None;
        }
        let lines = GetDIBits(
            dc,
            handle as HBITMAP,
            0,
            height as u32,
            buffer.as_mut_ptr() as *mut _,
            &mut info,
            DIB_RGB_COLORS,
        );
        DeleteDC(dc);
        if lines == 0 {
            return None;
        }
        let mut rgba = Vec::with_capacity(buffer.len());
        for pixel in buffer.chunks_exact(4) {
            rgba.extend_from_slice(&[pixel[2], pixel[1], pixel[0], 255]);
        }
        let image = image::RgbaImage::from_raw(width as u32, height as u32, rgba)?;
        let mut png = Vec::new();
        image::DynamicImage::ImageRgba8(image)
            .write_to(&mut std::io::Cursor::new(&mut png), image::ImageFormat::Png)
            .ok()?;
        Some(png)
    }
}

fn read_hbitmap_image() -> Option<ClipboardImage> {
    for name in ["Bitmap", "System.Drawing.Bitmap"] {
        let format = unsafe { RegisterClipboardFormatW(wide(name).as_ptr()) };
        if format == 0 || unsafe { IsClipboardFormatAvailable(format) } == 0 {
            continue;
        }
        let handle = unsafe { GetClipboardData(format) };
        if handle.is_null() {
            continue;
        }
        if let Some(png) = hbitmap_to_png(handle as isize) {
            return Some(ClipboardImage::Png(png));
        }
    }
    None
}

fn read_image(png_format: u32) -> Option<ClipboardImage> {
    unsafe {
        if png_format != 0 && IsClipboardFormatAvailable(png_format) != 0 {
            if let Some(data) = read_bytes(png_format) {
                return Some(ClipboardImage::Png(data));
            }
        }
        if IsClipboardFormatAvailable(CF_DIB) != 0 {
            if let Some(data) = read_bytes(CF_DIB) {
                /* 统一转为 PNG 发送：Mac 端对 CF_DIB 的兼容不佳。 */
                if let Some(png) = dib_to_png(&data) {
                    return Some(ClipboardImage::Png(png));
                }
                return Some(ClipboardImage::Bitmap(data));
            }
        }
    }
    read_hbitmap_image()
}

fn read_files() -> Option<Vec<PathBuf>> {
    unsafe {
        if IsClipboardFormatAvailable(CF_HDROP) == 0 {
            return None;
        }
        let handle = GetClipboardData(CF_HDROP);
        if handle.is_null() {
            return None;
        }
        let count = DragQueryFileW(handle as _, u32::MAX, null_mut(), 0);
        if count == 0 {
            return None;
        }
        let mut paths = Vec::new();
        for index in 0..count {
            let length = DragQueryFileW(handle as _, index, null_mut(), 0);
            if length == 0 {
                continue;
            }
            let mut buffer = vec![0u16; length as usize + 1];
            let written =
                DragQueryFileW(handle as _, index, buffer.as_mut_ptr(), buffer.len() as u32);
            if written == 0 {
                continue;
            }
            if let Ok(text) = String::from_utf16(&buffer[..written as usize]) {
                paths.push(PathBuf::from(text));
            }
        }
        if paths.is_empty() {
            None
        } else {
            Some(paths)
        }
    }
}

fn directory_size(path: &Path, limit: u64) -> u64 {
    let mut budget = 8192usize;
    directory_size_walk(path, limit, &mut budget)
}

fn directory_size_walk(path: &Path, limit: u64, budget: &mut usize) -> u64 {
    let mut size = 0u64;
    if let Ok(entries) = std::fs::read_dir(path) {
        for entry in entries.flatten() {
            if *budget == 0 {
                return limit.saturating_add(1);
            }
            *budget -= 1;
            let entry_path = entry.path();
            if let Ok(values) = std::fs::symlink_metadata(&entry_path) {
                if values.file_type().is_symlink() {
                    continue;
                }
                if values.is_file() {
                    size = size.saturating_add(values.len());
                } else if values.is_dir() {
                    size = size.saturating_add(directory_size_walk(
                        &entry_path,
                        limit.saturating_sub(size),
                        budget,
                    ));
                }
            }
            if size > limit {
                break;
            }
        }
    }
    size
}

fn local_file_offer(paths: &[PathBuf]) -> Option<LocalFileOffer> {
    let mut items = Vec::new();
    let mut by_id = HashMap::new();
    for path in paths {
        let Ok(values) = std::fs::symlink_metadata(path) else {
            continue;
        };
        if values.file_type().is_symlink() {
            continue;
        }
        let Some(name) = path
            .file_name()
            .map(|name| name.to_string_lossy().to_string())
        else {
            continue;
        };
        let kind;
        let size;
        let archive;
        if values.is_file() {
            kind = FileClipboardItemKind::File;
            size = values.len();
            archive = None;
            if size > MAXIMUM_FILE_SIZE {
                crate::log(&format!("clipboard: skipping oversized file {name}"));
                continue;
            }
        } else if values.is_dir() {
            kind = FileClipboardItemKind::Directory;
            size = 0;
            archive = Some(FileClipboardArchiveFormat::Zip);
            let total = directory_size(path, MAXIMUM_FILE_SIZE);
            if total > MAXIMUM_FILE_SIZE {
                crate::log(&format!("clipboard: skipping oversized directory {name}"));
                continue;
            }
        } else {
            continue;
        }
        let id = Uuid::new_v4();
        let modified = values
            .modified()
            .ok()
            .and_then(|time| time.duration_since(std::time::UNIX_EPOCH).ok())
            .map(|duration| duration.as_millis() as i64);
        let Ok(item) = FileClipboardItem::new(id, name, kind, size, modified, archive) else {
            continue;
        };
        items.push(item);
        by_id.insert(id, path.clone());
    }
    if items.is_empty() {
        return None;
    }
    let offer = FileClipboardOffer::new(Uuid::new_v4(), items).ok()?;
    Some(LocalFileOffer {
        offer,
        paths: by_id,
    })
}

fn read_clipboard(png_format: u32) -> Result<Option<LocalClipboard>> {
    open_clipboard()?;
    let text = read_text();
    let files = read_files();
    let image = read_image(png_format);
    unsafe { CloseClipboard() };
    {
        let hdrop = unsafe { IsClipboardFormatAvailable(CF_HDROP) };
        let dib = unsafe { IsClipboardFormatAvailable(CF_DIB) };
        let png = if png_format != 0 { unsafe { IsClipboardFormatAvailable(png_format) } } else { 0 };
        let bmp = unsafe {
            IsClipboardFormatAvailable(RegisterClipboardFormatW(wide("Bitmap").as_ptr()))
        };
        let first = files
            .as_ref()
            .and_then(|values| values.first())
            .map(|path| path.display().to_string())
            .unwrap_or_default();
        crate::log(&format!(
            "clipboard read text={} files={} image={} avail[hdrop={hdrop} dib={dib} png={png} bmp={bmp}] first={first}",
            text.is_some(),
            files.is_some(),
            image.is_some()
        ));
    }

    /* 文件优先：复制实体图片文件时系统会同时放文件 URL 和图标预览图，应按文件处理。 */
    if let Some(paths) = files {
        if let Some(local) = local_file_offer(&paths) {
            return Ok(Some(LocalClipboard {
                snapshot: ClipboardSnapshot {
                    text,
                    file_offer: Some(local.offer.clone()),
                    image: None,
                },
                files: Some(local),
            }));
        }
    }
    if let Some(image) = image {
        return Ok(Some(LocalClipboard {
            snapshot: ClipboardSnapshot {
                text,
                file_offer: None,
                image: Some(image),
            },
            files: None,
        }));
    }
    if let Some(text) = text {
        return Ok(Some(LocalClipboard {
            snapshot: ClipboardSnapshot {
                text: Some(text),
                file_offer: None,
                image: None,
            },
            files: None,
        }));
    }
    Ok(None)
}

fn global_copy(data: &[u8]) -> HANDLE {
    unsafe {
        let handle = GlobalAlloc(GMEM_MOVEABLE, data.len());
        if handle.is_null() {
            return null_mut();
        }
        let pointer = GlobalLock(handle);
        if pointer.is_null() {
            return null_mut();
        }
        std::ptr::copy_nonoverlapping(data.as_ptr(), pointer as *mut u8, data.len());
        GlobalUnlock(handle);
        handle
    }
}

pub fn write_text(text: &str) -> Result<()> {
    let mut data: Vec<u16> = text.encode_utf16().collect();
    data.push(0);
    let bytes = unsafe { std::slice::from_raw_parts(data.as_ptr() as *const u8, data.len() * 2) };
    open_clipboard()?;
    unsafe {
        EmptyClipboard();
        let handle = global_copy(bytes);
        if handle.is_null() || SetClipboardData(CF_TEXT_UNICODE, handle).is_null() {
            CloseClipboard();
            return Err(anyhow!("set clipboard text failed"));
        }
        CloseClipboard();
    }
    Ok(())
}

fn png_to_dib(data: &[u8]) -> Option<Vec<u8>> {
    let image = image::load_from_memory_with_format(data, image::ImageFormat::Png).ok()?;
    let rgba = image.to_rgba8();
    let width = rgba.width() as i32;
    let height = rgba.height() as i32;
    if width <= 0 || height <= 0 {
        return None;
    }
    let mut dib = Vec::with_capacity(40 + (width * height * 4) as usize);
    dib.extend_from_slice(&40u32.to_le_bytes());
    dib.extend_from_slice(&width.to_le_bytes());
    dib.extend_from_slice(&height.to_le_bytes());
    dib.extend_from_slice(&1u16.to_le_bytes());
    dib.extend_from_slice(&32u16.to_le_bytes());
    dib.extend_from_slice(&0u32.to_le_bytes());
    dib.extend_from_slice(&((width * height * 4) as u32).to_le_bytes());
    dib.extend_from_slice(&0i32.to_le_bytes());
    dib.extend_from_slice(&0i32.to_le_bytes());
    dib.extend_from_slice(&0u32.to_le_bytes());
    dib.extend_from_slice(&0u32.to_le_bytes());
    for y in (0..height).rev() {
        for x in 0..width {
            let pixel = rgba.get_pixel(x as u32, y as u32);
            dib.extend_from_slice(&[pixel[2], pixel[1], pixel[0], pixel[3]]);
        }
    }
    Some(dib)
}

pub fn write_image(image: &ClipboardImage, png_format: u32) -> Result<()> {
    open_clipboard()?;
    let result = unsafe {
        EmptyClipboard();
        let mut success = true;
        match image {
            ClipboardImage::Png(data) => {
                if png_format != 0 {
                    let handle = global_copy(data);
                    if handle.is_null() || SetClipboardData(png_format, handle).is_null() {
                        success = false;
                    }
                }
                if let Some(dib) = png_to_dib(data) {
                    let handle = global_copy(&dib);
                    if handle.is_null() || SetClipboardData(CF_DIB, handle).is_null() {
                        success = false;
                    }
                }
            }
            ClipboardImage::Bitmap(data) => {
                let handle = global_copy(data);
                if handle.is_null() || SetClipboardData(CF_DIB, handle).is_null() {
                    success = false;
                }
            }
        }
        CloseClipboard();
        success
    };
    if result {
        Ok(())
    } else {
        Err(anyhow!("set clipboard image failed"))
    }
}

pub fn write_files(paths: &[PathBuf]) -> Result<()> {
    if paths.is_empty() {
        return Err(anyhow!("no paths"));
    }
    let mut text = Vec::new();
    for path in paths {
        text.extend(path.as_os_str().encode_wide());
        text.push(0);
    }
    text.push(0);
    let header_size = 20u32;
    let mut data = Vec::with_capacity(header_size as usize + text.len() * 2);
    data.extend_from_slice(&header_size.to_le_bytes());
    data.extend_from_slice(&0i32.to_le_bytes());
    data.extend_from_slice(&0i32.to_le_bytes());
    data.extend_from_slice(&0i32.to_le_bytes());
    data.extend_from_slice(&1i32.to_le_bytes());
    let mut text_bytes = Vec::with_capacity(text.len() * 2);
    for value in &text {
        text_bytes.extend_from_slice(&value.to_le_bytes());
    }
    data.extend_from_slice(&text_bytes);
    open_clipboard()?;
    unsafe {
        EmptyClipboard();
        let handle = global_copy(&data);
        if handle.is_null() || SetClipboardData(CF_HDROP, handle).is_null() {
            CloseClipboard();
            return Err(anyhow!("set clipboard files failed"));
        }
        CloseClipboard();
    }
    Ok(())
}

/* ------------------------------------------------------------------ */
/* 独立剪贴板 I/O 线程：所有阻塞的 Win32 剪贴板操作都在此线程执行，   */
/* 不占用 tokio 运行时，属主挂起/大目录遍历也不会拖死输入链路。       */
/* ------------------------------------------------------------------ */
pub enum ClipboardCommand {
    WriteText(String),
    WriteImage(ClipboardImage),
    WriteFiles(Vec<PathBuf>),
    ForceRefresh,
}

#[derive(Clone)]
pub enum ClipboardEvent {
    Local(LocalClipboard),
}

static COMMANDS: std::sync::OnceLock<std::sync::mpsc::Sender<ClipboardCommand>> =
    std::sync::OnceLock::new();
static EVENTS: std::sync::OnceLock<tokio::sync::broadcast::Sender<ClipboardEvent>> =
    std::sync::OnceLock::new();

pub fn ensure_started() {
    if COMMANDS.get().is_some() {
        return;
    }
    let (command_tx, command_rx) = std::sync::mpsc::channel::<ClipboardCommand>();
    let (event_tx, _) = tokio::sync::broadcast::channel::<ClipboardEvent>(64);
    if COMMANDS.set(command_tx).is_err() {
        return;
    }
    let _ = EVENTS.set(event_tx.clone());
    std::thread::Builder::new()
        .name("inputleap-clipboard".into())
        .spawn(move || {
            let mut monitor = ClipboardMonitor::new();
            let mut last_beat = std::time::Instant::now();
            loop {
                /* 任何意外的 panic（COM/内存异常等）都被捕获并记录，线程继续跑：
                 * 剪贴板状态靠序列号轮询自动回正。 */
                let outcome = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                    let mut disconnected = false;
                    loop {
                        match command_rx.try_recv() {
                            Ok(ClipboardCommand::WriteText(text)) => {
                                if write_text(&text).is_ok() {
                                    monitor.mark_remote_write();
                                }
                            }
                            Ok(ClipboardCommand::WriteImage(image)) => {
                                crate::log("clipboard: write image requested");
                                match write_image(&image, monitor.png_format()) {
                                    Ok(()) => monitor.mark_remote_write(),
                                    Err(error) => crate::log(&format!(
                                        "clipboard: write image failed: {error:#}"
                                    )),
                                }
                            }
                            Ok(ClipboardCommand::WriteFiles(paths)) => {
                                if write_files(&paths).is_ok() {
                                    monitor.mark_remote_write();
                                }
                            }
                            Ok(ClipboardCommand::ForceRefresh) => monitor.force_refresh(),
                            Err(std::sync::mpsc::TryRecvError::Empty) => break,
                            Err(std::sync::mpsc::TryRecvError::Disconnected) => {
                                disconnected = true;
                                break;
                            }
                        }
                    }
                    if disconnected {
                        return false;
                    }
                    if let Some(local) = helper_read(&mut monitor) {
                        let _ = event_tx.send(ClipboardEvent::Local(local));
                    }
                    true
                }));
                match outcome {
                    Ok(true) => {}
                    Ok(false) => {
                        crate::log("clipboard: io thread stopped");
                        return;
                    }
                    Err(_) => {
                        crate::log("clipboard: io panic caught, continuing");
                    }
                }
                if last_beat.elapsed() > std::time::Duration::from_secs(30) {
                    last_beat = std::time::Instant::now();
                    crate::log("clipboard: io alive");
                }
                std::thread::sleep(std::time::Duration::from_millis(100));
            }
        })
        .ok();
}

pub fn request_write_text(text: String) {
    if let Some(sender) = COMMANDS.get() {
        let _ = sender.send(ClipboardCommand::WriteText(text));
    }
}

pub fn request_write_image(image: ClipboardImage) {
    if let Some(sender) = COMMANDS.get() {
        let _ = sender.send(ClipboardCommand::WriteImage(image));
    }
}

pub fn request_write_files(paths: Vec<PathBuf>) {
    if let Some(sender) = COMMANDS.get() {
        let _ = sender.send(ClipboardCommand::WriteFiles(paths));
    }
}

pub fn request_force_refresh() {
    if let Some(sender) = COMMANDS.get() {
        let _ = sender.send(ClipboardCommand::ForceRefresh);
    }
}

pub fn subscribe() -> tokio::sync::broadcast::Receiver<ClipboardEvent> {
    ensure_started();
    EVENTS
        .get()
        .expect("clipboard events")
        .subscribe()
}

/* ------------------------------------------------------------------ */
/* 剪贴板读取辅助进程：隔离第三方剪贴板的病态行为（延迟渲染死锁等）。 */
/* 读取超时即强杀子进程，系统随线程死亡释放剪贴板锁，主进程自动重试。 */
/* ------------------------------------------------------------------ */

pub fn run_helper(base_path: &str) -> i32 {
    let base = PathBuf::from(base_path);
    let png_format = unsafe { RegisterClipboardFormatW(wide("PNG").as_ptr()) };
    let local = match read_clipboard(png_format) {
        Ok(Some(local)) => local,
        Ok(None) => return 2,
        Err(_) => return 1,
    };
    let mut meta = String::new();
    if let Some(text) = &local.snapshot.text {
        if std::fs::write(base.with_extension("txt"), text).is_err() {
            return 1;
        }
        meta.push_str("text=1\n");
    } else {
        meta.push_str("text=0\n");
    }
    match &local.snapshot.image {
        Some(ClipboardImage::Png(data)) => {
            if std::fs::write(base.with_extension("img"), data).is_err() {
                return 1;
            }
            meta.push_str("image=png\n");
        }
        Some(ClipboardImage::Bitmap(data)) => {
            if std::fs::write(base.with_extension("img"), data).is_err() {
                return 1;
            }
            meta.push_str("image=dib\n");
        }
        None => meta.push_str("image=none\n"),
    }
    if let Some(files) = &local.files {
        let Ok(encoded) = il_proto::FileClipboardMessage::Offer(files.offer.clone()).encode()
        else {
            return 1;
        };
        if std::fs::write(base.with_extension("offer"), encoded).is_err() {
            return 1;
        }
        let mut paths = String::new();
        for item in &files.offer.items {
            if let Some(path) = files.paths.get(&item.id) {
                paths.push_str(&path.display().to_string());
                paths.push('\n');
            } else {
                paths.push('\n');
            }
        }
        if std::fs::write(base.with_extension("paths"), paths).is_err() {
            return 1;
        }
        meta.push_str("files=1\n");
    } else {
        meta.push_str("files=0\n");
    }
    if std::fs::write(base.with_extension("meta"), meta).is_err() {
        return 1;
    }
    0
}

fn helper_cleanup(base: &Path) {
    for extension in ["meta", "txt", "img", "offer", "paths"] {
        let _ = std::fs::remove_file(base.with_extension(extension));
    }
}

fn parse_helper_output(base: &Path) -> Option<LocalClipboard> {
    let meta = std::fs::read_to_string(base.with_extension("meta")).ok()?;
    let mut text = None;
    let mut image = None;
    let mut files = None;
    for line in meta.lines() {
        if line == "text=1" {
            text = std::fs::read_to_string(base.with_extension("txt")).ok();
        } else if line == "image=png" {
            image = std::fs::read(base.with_extension("img")).ok().map(ClipboardImage::Png);
        } else if line == "image=dib" {
            image = std::fs::read(base.with_extension("img")).ok().map(ClipboardImage::Bitmap);
        } else if line == "files=1" {
            let encoded = std::fs::read(base.with_extension("offer")).ok()?;
            let offer = match il_proto::FileClipboardMessage::decode(&encoded).ok()? {
                il_proto::FileClipboardMessage::Offer(offer) => offer,
                _ => return None,
            };
            let raw_paths = std::fs::read_to_string(base.with_extension("paths")).ok()?;
            let mut paths = HashMap::new();
            for (item, path) in offer.items.iter().zip(raw_paths.lines()) {
                if !path.is_empty() {
                    paths.insert(item.id, PathBuf::from(path));
                }
            }
            files = Some(LocalFileOffer {
                offer: offer.clone(),
                paths,
            });
        }
    }
    if text.is_none() && image.is_none() && files.is_none() {
        return None;
    }
    Some(LocalClipboard {
        snapshot: ClipboardSnapshot {
            text,
            file_offer: files.as_ref().map(|value| value.offer.clone()),
            image,
        },
        files,
    })
}

fn helper_read(monitor: &mut ClipboardMonitor) -> Option<LocalClipboard> {
    /* 仅忽略本次虚拟文件宿主，避免吞掉紧随其后的本地复制。 */
    if crate::filehost::owns_clipboard() {
        monitor.mark_remote_write();
        return None;
    }
    let sequence = unsafe { GetClipboardSequenceNumber() };
    if let Some(ignore) = monitor.ignore_sequence {
        if sequence == ignore {
            monitor.ignore_sequence = None;
            monitor.last_sequence = sequence;
            return None;
        }
    }
    if sequence == monitor.last_sequence {
        return None;
    }
    if monitor.failed_sequence == sequence && monitor.failed_count >= 5 {
        return None;
    }
    let mut mark_failure = |monitor: &mut ClipboardMonitor| {
        if monitor.failed_sequence == sequence {
            monitor.failed_count += 1;
        } else {
            monitor.failed_sequence = sequence;
            monitor.failed_count = 1;
        }
        if monitor.failed_count >= 5 {
            monitor.last_sequence = sequence;
            crate::log("clipboard: read skipped after retries");
        }
    };
    if clipboard_owner_hung() {
        mark_failure(monitor);
        return None;
    }
    static HELPER_COUNTER: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);
    let counter = HELPER_COUNTER.fetch_add(1, std::sync::atomic::Ordering::Relaxed);
    let base = std::env::temp_dir().join(format!(
        "il-clipboard-{}-{counter}",
        std::process::id()
    ));
    let exe = match std::env::current_exe() {
        Ok(value) => value,
        Err(_) => return None,
    };
    let spawn = std::process::Command::new(exe)
        .arg("--clipboard-helper")
        .arg(&base)
        .stdin(std::process::Stdio::null())
        .stdout(std::process::Stdio::null())
        .stderr(std::process::Stdio::null())
        .spawn();
    let mut child = match spawn {
        Ok(child) => child,
        Err(error) => {
            crate::log(&format!("clipboard: helper spawn failed: {error}"));
            mark_failure(monitor);
            return None;
        }
    };
    let deadline = std::time::Instant::now() + std::time::Duration::from_millis(2500);
    loop {
        match child.try_wait() {
            Ok(Some(status)) => {
                let local = if status.success() {
                    parse_helper_output(&base)
                } else {
                    None
                };
                helper_cleanup(&base);
                if local.is_some() || status.code() == Some(2) {
                    monitor.last_sequence = sequence;
                    monitor.failed_sequence = 0;
                    monitor.failed_count = 0;
                } else {
                    mark_failure(monitor);
                }
                return local;
            }
            Ok(None) => {
                if std::time::Instant::now() >= deadline {
                    let _ = child.kill();
                    let _ = child.wait();
                    crate::log("clipboard: helper timed out, killed (state will retry)");
                    helper_cleanup(&base);
                    mark_failure(monitor);
                    return None;
                }
                std::thread::sleep(std::time::Duration::from_millis(30));
            }
            Err(_) => {
                let _ = child.kill();
                let _ = child.wait();
                helper_cleanup(&base);
                mark_failure(monitor);
                return None;
            }
        }
    }
}
