use std::path::PathBuf;
use std::time::{Duration, SystemTime};

const RETENTION: Duration = Duration::from_secs(7 * 24 * 60 * 60);

fn cleanup_once(directory: &PathBuf) {
    let Ok(entries) = std::fs::read_dir(directory) else {
        return;
    };
    let now = SystemTime::now();
    for entry in entries.flatten() {
        let path = entry.path();
        if !path.is_dir() {
            continue;
        }
        let Some(name) = path.file_name().and_then(|name| name.to_str()) else {
            continue;
        };
        if uuid::Uuid::parse_str(name).is_err() {
            continue;
        }
        let Ok(metadata) = std::fs::metadata(&path) else {
            continue;
        };
        let Ok(modified) = metadata.modified() else {
            continue;
        };
        if now.duration_since(modified).unwrap_or_default() > RETENTION {
            let _ = std::fs::remove_dir_all(&path);
        }
    }
}

pub fn start(runtime: &tokio::runtime::Runtime, directories: Vec<PathBuf>) {
    if directories.is_empty() {
        return;
    }
    runtime.spawn(async move {
        loop {
            let directories = directories.clone();
            let _ = tokio::task::spawn_blocking(move || {
                for directory in directories {
                    cleanup_once(&directory);
                }
            })
            .await;
            tokio::time::sleep(Duration::from_secs(6 * 60 * 60)).await;
        }
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ignores_non_uuid_directories() {
        let directory = std::env::temp_dir().join(format!("il-cleanup-{}", uuid::Uuid::new_v4()));
        std::fs::create_dir_all(directory.join("keep")).unwrap();
        cleanup_once(&directory);
        assert!(directory.join("keep").exists());
        let _ = std::fs::remove_dir_all(directory);
    }
}
