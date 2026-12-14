use std::fs::OpenOptions;
use std::io::Write;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, AtomicU8, Ordering};
use std::sync::Mutex;

pub const ERROR: u8 = 0;
pub const WARNING: u8 = 1;
pub const NOTE: u8 = 2;
pub const INFO: u8 = 3;
pub const DEBUG: u8 = 4;

static LEVEL: AtomicU8 = AtomicU8::new(INFO);
static FILE_ENABLED: AtomicBool = AtomicBool::new(true);
static FILE_PATH: Mutex<String> = Mutex::new(String::new());

pub fn configure(level: &str, to_file: bool, file: &str) {
    LEVEL.store(level_from_name(level), Ordering::Relaxed);
    FILE_ENABLED.store(to_file, Ordering::Relaxed);
    if let Ok(mut path) = FILE_PATH.lock() {
        *path = file.trim().to_string();
    }
}

pub fn level_from_name(name: &str) -> u8 {
    match name {
        "Error" => ERROR,
        "Warning" => WARNING,
        "Note" => NOTE,
        "Info" => INFO,
        "Debug" | "Debug1" | "Debug2" => DEBUG,
        _ => INFO,
    }
}

pub fn info(message: &str) {
    write(INFO, message);
}

fn write(level: u8, message: &str) {
    if level > LEVEL.load(Ordering::Relaxed) || !FILE_ENABLED.load(Ordering::Relaxed) {
        return;
    }
    let custom = FILE_PATH
        .lock()
        .map(|value| value.clone())
        .unwrap_or_default();
    let path = if custom.is_empty() {
        let directory = crate::settings::data_dir().map(PathBuf::from).unwrap_or_else(|| {
            let base = std::env::var("LOCALAPPDATA").unwrap_or_else(|_| "C:\\".into());
            PathBuf::from(base).join("InputLeap")
        });
        directory.join("agent.log")
    } else {
        PathBuf::from(custom)
    };
    if let Some(parent) = path.parent() {
        let _ = std::fs::create_dir_all(parent);
    }
    if let Ok(mut file) = OpenOptions::new().create(true).append(true).open(&path) {
        let _ = writeln!(file, "{} {message}", timestamp());
    }
}

fn timestamp() -> String {
    let seconds = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|value| value.as_secs())
        .unwrap_or(0);
    let local = seconds + 8 * 3600;
    format!(
        "{:02}:{:02}:{:02}",
        (local / 3600) % 24,
        (local / 60) % 60,
        local % 60
    )
}
