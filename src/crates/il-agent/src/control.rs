use anyhow::{anyhow, Context, Result};
use il_proto::{Message, PacketStreamFilter};
use std::time::{Duration, Instant};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::TcpStream;
use tokio_rustls::TlsConnector;

use crate::settings::{settings_path, Settings};
use crate::tls;

fn ssl_directory() -> std::path::PathBuf {
    settings_path()
        .parent()
        .map(|parent| parent.join("SSL"))
        .unwrap_or_else(|| std::path::PathBuf::from("SSL"))
}

fn log(message: &str) {
    crate::log(message);
}

async fn send<W: AsyncWriteExt + Unpin>(writer: &mut W, message: &Message) -> Result<()> {
    writer.write_all(&message.encode_framed()).await?;
    Ok(())
}

pub async fn test_control(settings: &Settings) -> Result<()> {
    let ssl = ssl_directory();
    let identity = tls::load_identity(&ssl.join("InputLeap.pem"))?;
    let trusted_file = if settings.client() {
        "TrustedServers.txt"
    } else {
        "TrustedClients.txt"
    };
    let trusted = tls::read_fingerprints(&ssl.join("Fingerprints").join(trusted_file))?;
    log(&format!(
        "control: identity {:02x?}, {} trusted peer(s)",
        identity.fingerprint,
        trusted.len()
    ));

    let config = tls::control_client_config(identity, trusted)?;
    let connector = TlsConnector::from(config);
    let host = settings.server_host.trim().to_string();
    let address = format!("{host}:{}", settings.port);
    log(&format!("control: connecting {address}"));
    let tcp = TcpStream::connect(&address)
        .await
        .with_context(|| format!("connect {address}"))?;
    tcp.set_nodelay(true)?;
    let name = tls::server_name(&host)?;
    let stream = connector
        .connect(name, tcp)
        .await
        .context("TLS handshake")?;
    log("control: TLS ready");
    let (mut reader, mut writer) = tokio::io::split(stream);

    let mut filter = PacketStreamFilter::new();
    let mut buffer = [0u8; 4096];
    let mut negotiated_minor: Option<u16> = None;
    let mut ready_at: Option<Instant> = None;
    let started = Instant::now();

    loop {
        if let Some(ready) = ready_at {
            if ready.elapsed() > Duration::from_secs(2) {
                log("control: test complete");
                return Ok(());
            }
        }
        if started.elapsed() > Duration::from_secs(15) {
            return Err(anyhow!("control test timed out"));
        }

        let read = tokio::time::timeout(Duration::from_secs(5), reader.read(&mut buffer)).await;
        let count = match read {
            Ok(Ok(count)) => count,
            Ok(Err(error)) => return Err(error).context("read control stream"),
            Err(_) => return Err(anyhow!("control read timed out")),
        };
        if count == 0 {
            return Err(anyhow!("control stream closed"));
        }
        filter.append(&buffer[..count]);
        while let Some(payload) = filter.pop_next_packet()? {
            let message = Message::decode(&payload)?;
            match message {
                Message::Hello { major, minor } => {
                    if major != 1 {
                        return Err(anyhow!("incompatible server major {major}"));
                    }
                    let minor = minor.min(il_proto::PROTOCOL_MINOR);
                    negotiated_minor = Some(minor);
                    send(
                        &mut writer,
                        &Message::HelloBack {
                            major: 1,
                            minor,
                            client_name: settings.screen_name(),
                        },
                    )
                    .await?;
                    log(&format!("control: hello-back minor={minor}"));
                }
                Message::QueryInfo => {
                    let width = 1920u16;
                    let height = 1080u16;
                    send(
                        &mut writer,
                        &Message::Info {
                            x: 0,
                            y: 0,
                            w: width,
                            h: height,
                            warp: 0,
                            mx: width / 2,
                            my: height / 2,
                        },
                    )
                    .await?;
                    log("control: DINF sent");
                }
                Message::SetOptions { options } => {
                    log(&format!("control: ready, DSOP {options:?}"));
                    ready_at = Some(Instant::now());
                }
                Message::KeepAlive => {
                    send(&mut writer, &Message::KeepAlive).await?;
                    send(&mut writer, &Message::NoOp).await?;
                }
                Message::Close | Message::Bad => {
                    return Err(anyhow!("server closed the session"));
                }
                Message::Incompatible { major, minor } => {
                    return Err(anyhow!("server incompatible {major}.{minor}"));
                }
                Message::Clipboard { data, .. } => {
                    log(&format!("control: clipboard {} bytes", data.len()));
                }
                Message::FileClipboard { data } => {
                    log(&format!("control: file clipboard {} bytes", data.len()));
                }
                Message::Enter { x, y, .. } => {
                    log(&format!("control: enter {x},{y}"));
                }
                Message::Leave => log("control: leave"),
                Message::MouseMove { x, y } => {
                    let _ = (x, y);
                }
                other => {
                    let _ = other;
                }
            }
        }
        let _ = negotiated_minor;
    }
}
