use anyhow::{Context, Result};
use serde::Deserialize;
use std::path::{Path, PathBuf};
use std::sync::OnceLock;

static DATA_DIR: OnceLock<PathBuf> = OnceLock::new();

pub fn set_data_dir(path: PathBuf) {
    let _ = DATA_DIR.set(path);
}

pub fn data_dir() -> Option<&'static Path> {
    DATA_DIR.get().map(PathBuf::as_path)
}

#[derive(Debug, Clone, Deserialize, Default)]
#[serde(default)]
pub struct HotkeyConfig {
    #[serde(default)]
    #[allow(dead_code)]
    pub id: String,
    #[serde(default)]
    pub key: String,
    #[serde(default)]
    pub actions: Vec<String>,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(default)]
pub struct Settings {
    #[serde(rename = "Role")]
    pub role: u8,
    #[serde(rename = "ServerHost")]
    pub server_host: String,
    #[serde(rename = "Port")]
    pub port: u16,
    #[serde(rename = "ClipboardSharingEnabled")]
    pub clipboard_sharing_enabled: bool,
    #[serde(rename = "FileTransferEnabled")]
    pub file_transfer_enabled: bool,
    #[serde(rename = "Language")]
    pub language: String,
    #[serde(rename = "UseTls")]
    pub use_tls: bool,
    #[serde(rename = "LocalScreenName")]
    pub local_screen_name: String,
    #[serde(rename = "RequireClientCertificate")]
    pub require_client_certificate: bool,
    #[serde(rename = "FileTransferDirectory")]
    pub file_transfer_directory: String,
    #[serde(rename = "ServerScreenGrid")]
    pub server_screen_grid: Option<Vec<Vec<Option<String>>>>,
    #[serde(rename = "LeftScreenName")]
    pub left_screen_name: String,
    #[serde(rename = "RightScreenName")]
    pub right_screen_name: String,
    #[serde(rename = "UpScreenName")]
    pub up_screen_name: String,
    #[serde(rename = "DownScreenName")]
    pub down_screen_name: String,
    #[serde(rename = "Enabled")]
    pub enabled: bool,
    #[serde(rename = "NetworkAddress")]
    pub network_address: String,
    #[serde(rename = "ShowTrayIcon")]
    pub show_tray_icon: bool,
    #[serde(rename = "MinimizeToTray")]
    pub minimize_to_tray: bool,
    #[serde(rename = "HideOnStartup")]
    pub hide_on_startup: bool,
    #[serde(rename = "AutoStart")]
    pub auto_start: bool,
    #[serde(rename = "LogLevel")]
    pub log_level: String,
    #[serde(rename = "LogToFile")]
    pub log_to_file: bool,
    #[serde(rename = "LogFile")]
    pub log_file: String,
    #[serde(rename = "ClipboardSharingMaxSize")]
    pub clipboard_sharing_max_size: u64,
    #[serde(rename = "DeadCornerTopLeft")]
    pub dead_corner_top_left: bool,
    #[serde(rename = "DeadCornerTopRight")]
    pub dead_corner_top_right: bool,
    #[serde(rename = "DeadCornerBottomLeft")]
    pub dead_corner_bottom_left: bool,
    #[serde(rename = "DeadCornerBottomRight")]
    pub dead_corner_bottom_right: bool,
    #[serde(rename = "DeadCornerSize")]
    pub dead_corner_size: u16,
    #[serde(rename = "Hotkeys", default)]
    pub hotkeys: Vec<HotkeyConfig>,
    #[serde(rename = "SwitchAfterWaiting")]
    pub switch_after_waiting: bool,
    #[serde(rename = "SwitchAfterWaitingMilliseconds")]
    pub switch_after_waiting_ms: u32,
    #[serde(rename = "SwitchOnDoubleTap")]
    pub switch_on_double_tap: bool,
    #[serde(rename = "SwitchOnDoubleTapMilliseconds")]
    pub switch_on_double_tap_ms: u32,
    #[serde(rename = "CheckClientsEvery")]
    pub check_clients_every: bool,
    #[serde(rename = "CheckClientsEveryMilliseconds")]
    pub check_clients_every_ms: u32,
    #[serde(rename = "UseRelativeMouseMoves")]
    pub use_relative_mouse_moves: bool,
    #[serde(rename = "SynchronizeScreenSavers")]
    pub synchronize_screensavers: bool,
    #[serde(rename = "DontTakeForegroundWindow")]
    pub dont_take_foreground_window: bool,
    #[serde(rename = "IgnoreAutoConfigClients")]
    pub ignore_auto_config_clients: bool,
}

impl Default for Settings {
    fn default() -> Self {
        Self {
            role: 0,
            server_host: "10.1.1.1".into(),
            port: 24800,
            clipboard_sharing_enabled: true,
            file_transfer_enabled: true,
            language: "zh-Hans".into(),
            use_tls: true,
            local_screen_name: String::new(),
            require_client_certificate: false,
            file_transfer_directory: String::new(),
            server_screen_grid: None,
            left_screen_name: String::new(),
            right_screen_name: String::new(),
            up_screen_name: String::new(),
            down_screen_name: String::new(),
            enabled: true,
            network_address: String::new(),
            show_tray_icon: true,
            minimize_to_tray: false,
            hide_on_startup: false,
            auto_start: false,
            log_level: "Info".into(),
            log_to_file: true,
            log_file: String::new(),
            clipboard_sharing_max_size: 100_000_000,
            dead_corner_top_left: false,
            dead_corner_top_right: false,
            dead_corner_bottom_left: false,
            dead_corner_bottom_right: false,
            dead_corner_size: 0,
            hotkeys: Vec::new(),
            switch_after_waiting: false,
            switch_after_waiting_ms: 250,
            switch_on_double_tap: false,
            switch_on_double_tap_ms: 250,
            check_clients_every: false,
            check_clients_every_ms: 5000,
            use_relative_mouse_moves: false,
            synchronize_screensavers: true,
            dont_take_foreground_window: false,
            ignore_auto_config_clients: false,
        }
    }
}

impl Settings {
    pub fn client(&self) -> bool {
        self.role == 1
    }

    pub fn screen_name(&self) -> String {
        if !self.local_screen_name.trim().is_empty() {
            return self.local_screen_name.trim().to_string();
        }
        std::env::var("COMPUTERNAME").unwrap_or_else(|_| "windows".into())
    }

    pub fn effective_grid(&self) -> Vec<Vec<Option<String>>> {
        if let Some(grid) = &self.server_screen_grid {
            return grid.clone();
        }
        let value = |name: &str| {
            let name = name.trim();
            if name.is_empty() {
                None
            } else {
                Some(name.to_string())
            }
        };
        vec![
            vec![None, None, value(&self.up_screen_name), None, None],
            vec![
                None,
                value(&self.left_screen_name),
                Some(self.screen_name()),
                value(&self.right_screen_name),
                None,
            ],
            vec![None, None, value(&self.down_screen_name), None, None],
        ]
    }

    pub fn transfer_directory(&self) -> PathBuf {
        if self.file_transfer_directory.trim().is_empty() {
            let profile = std::env::var("USERPROFILE").unwrap_or_else(|_| "C:\\".into());
            PathBuf::from(profile).join("Downloads").join("InputLeap")
        } else {
            PathBuf::from(self.file_transfer_directory.trim())
        }
    }
}

pub fn settings_path() -> PathBuf {
    if let Some(dir) = DATA_DIR.get() {
        return dir.join("settings.json");
    }
    let base = std::env::var("LOCALAPPDATA").unwrap_or_else(|_| "C:\\".into());
    PathBuf::from(base).join("InputLeap").join("settings.json")
}

pub fn load_settings(path: &Path) -> Result<Settings> {
    let data = std::fs::read(path).with_context(|| format!("read settings {}", path.display()))?;
    let settings: Settings = serde_json::from_slice(&data)
        .with_context(|| format!("parse settings {}", path.display()))?;
    Ok(settings)
}
