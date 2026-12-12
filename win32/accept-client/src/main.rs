use std::fmt;
use std::io::Write;
use std::path::PathBuf;
use std::sync::Arc;
use std::time::{Duration, Instant};

use anyhow::{anyhow, Context, Result};
use rustls::client::danger::{HandshakeSignatureValid, ServerCertVerified, ServerCertVerifier};
use rustls::pki_types::{CertificateDer, ServerName, UnixTime};
use rustls::{DigitallySignedStruct, Error as RustlsError, SignatureScheme};
use sha2::{Digest, Sha256};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::TcpStream;
use tokio_rustls::TlsConnector;

const PROTOCOL_MINOR: u16 = 8;
const HEARTBEAT_KEY: u32 = 0x4841_5254;
const HELLO_PREFIX: &[u8] = b"Barrier";

struct Args {
    name: String,
    log: PathBuf,
    seconds: u64,
    keepalive: bool,
    port: u16,
}

fn parse_args() -> Args {
    let mut args = Args {
        name: "ACCEPT-PC".into(),
        log: PathBuf::from("accept-client.log"),
        seconds: 120,
        keepalive: true,
        port: 24800,
    };
    let mut iter = std::env::args().skip(1);
    while let Some(arg) = iter.next() {
        match arg.as_str() {
            "--name" => args.name = iter.next().unwrap_or_default(),
            "--log" => args.log = PathBuf::from(iter.next().unwrap_or_default()),
            "--seconds" => {
                args.seconds = iter.next().and_then(|v| v.parse().ok()).unwrap_or(120)
            }
            "--port" => args.port = iter.next().and_then(|v| v.parse().ok()).unwrap_or(24800),
            "--no-keepalive" => args.keepalive = false,
            _ => {}
        }
    }
    args
}

struct PinnedVerifier {
    trusted: Vec<[u8; 32]>,
    provider: Arc<rustls::crypto::CryptoProvider>,
}

impl fmt::Debug for PinnedVerifier {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.debug_struct("PinnedVerifier").finish()
    }
}

impl ServerCertVerifier for PinnedVerifier {
    fn verify_server_cert(
        &self,
        end_entity: &CertificateDer<'_>,
        _intermediates: &[CertificateDer<'_>],
        _server_name: &ServerName<'_>,
        _ocsp: &[u8],
        _now: UnixTime,
    ) -> Result<ServerCertVerified, RustlsError> {
        let actual: [u8; 32] = Sha256::digest(end_entity.as_ref()).into();
        if self
            .trusted
            .iter()
            .any(|expected| expected.as_slice() == actual.as_slice())
        {
            Ok(ServerCertVerified::assertion())
        } else {
            Err(RustlsError::General("unpinned server certificate".into()))
        }
    }

    fn verify_tls12_signature(
        &self,
        message: &[u8],
        cert: &CertificateDer<'_>,
        dss: &DigitallySignedStruct,
    ) -> Result<HandshakeSignatureValid, RustlsError> {
        rustls::crypto::verify_tls12_signature(
            message,
            cert,
            dss,
            &self.provider.signature_verification_algorithms,
        )
    }

    fn verify_tls13_signature(
        &self,
        message: &[u8],
        cert: &CertificateDer<'_>,
        dss: &DigitallySignedStruct,
    ) -> Result<HandshakeSignatureValid, RustlsError> {
        rustls::crypto::verify_tls13_signature(
            message,
            cert,
            dss,
            &self.provider.signature_verification_algorithms,
        )
    }

    fn supported_verify_schemes(&self) -> Vec<SignatureScheme> {
        self.provider
            .signature_verification_algorithms
            .supported_schemes()
    }
}

fn ssl_directory() -> PathBuf {
    let base = std::env::var("LOCALAPPDATA").unwrap_or_else(|_| "C:\\".into());
    PathBuf::from(base).join("InputLeap").join("SSL")
}

fn load_identity() -> Result<(Vec<CertificateDer<'static>>, rustls::pki_types::PrivateKeyDer<'static>, [u8; 32])> {
    let path = ssl_directory().join("InputLeap.pem");
    let data = std::fs::read(&path).with_context(|| format!("read {}", path.display()))?;
    let mut cert_reader = std::io::BufReader::new(std::io::Cursor::new(&data));
    let certs: Vec<CertificateDer<'static>> = rustls_pemfile::certs(&mut cert_reader)
        .collect::<Result<Vec<_>, _>>()
        .context("parse certificates")?;
    if certs.is_empty() {
        return Err(anyhow!("no certificate in PEM"));
    }
    let mut key_reader = std::io::BufReader::new(std::io::Cursor::new(&data));
    let key = rustls_pemfile::private_key(&mut key_reader)
        .context("parse private key")?
        .ok_or_else(|| anyhow!("no private key in PEM"))?;
    let fingerprint: [u8; 32] = Sha256::digest(certs[0].as_ref()).into();
    Ok((certs, key, fingerprint))
}

fn frame(payload: &[u8]) -> Vec<u8> {
    let mut out = Vec::with_capacity(4 + payload.len());
    out.extend_from_slice(&(payload.len() as u32).to_be_bytes());
    out.extend_from_slice(payload);
    out
}

fn hello_back(name: &str) -> Vec<u8> {
    let mut p = Vec::new();
    p.extend_from_slice(HELLO_PREFIX);
    p.extend_from_slice(&1u16.to_be_bytes());
    p.extend_from_slice(&PROTOCOL_MINOR.to_be_bytes());
    p.extend_from_slice(&(name.len() as u32).to_be_bytes());
    p.extend_from_slice(name.as_bytes());
    frame(&p)
}

fn info_message() -> Vec<u8> {
    let mut p = Vec::new();
    p.extend_from_slice(b"DINF");
    for value in [0u16, 0, 1920, 1080, 0, 960, 540] {
        p.extend_from_slice(&value.to_be_bytes());
    }
    frame(&p)
}

fn simple(code: &[u8]) -> Vec<u8> {
    frame(code)
}

fn code_of(payload: &[u8]) -> String {
    if payload.len() >= HELLO_PREFIX.len() && &payload[..HELLO_PREFIX.len()] == HELLO_PREFIX {
        return "HELLO".into();
    }
    if payload.len() >= 4 {
        return String::from_utf8_lossy(&payload[..4]).to_string();
    }
    "SHORT".into()
}

fn describe(payload: &[u8]) -> String {
    let code = code_of(payload);
    match code.as_str() {
        "CINN" if payload.len() >= 12 => {
            let x = u16::from_be_bytes([payload[4], payload[5]]);
            let y = u16::from_be_bytes([payload[6], payload[7]]);
            let seq = u32::from_be_bytes([payload[8], payload[9], payload[10], payload[11]]);
            format!("ENTER x={x} y={y} seq={seq}")
        }
        "COUT" => "LEAVE".into(),
        "CSEC" if payload.len() >= 5 => format!("SCREENSAVER on={}", payload[4]),
        "DMMV" if payload.len() >= 8 => {
            let x = u16::from_be_bytes([payload[4], payload[5]]);
            let y = u16::from_be_bytes([payload[6], payload[7]]);
            format!("MOUSE_ABS x={x} y={y}")
        }
        "DMRM" if payload.len() >= 8 => {
            let dx = i16::from_be_bytes([payload[4], payload[5]]);
            let dy = i16::from_be_bytes([payload[6], payload[7]]);
            format!("MOUSE_REL dx={dx} dy={dy}")
        }
        "DSOP" if payload.len() >= 8 => {
            let count = u32::from_be_bytes([payload[4], payload[5], payload[6], payload[7]]) as usize;
            let mut values = Vec::new();
            let mut offset = 8;
            while values.len() < count && offset + 4 <= payload.len() {
                values.push(u32::from_be_bytes([
                    payload[offset],
                    payload[offset + 1],
                    payload[offset + 2],
                    payload[offset + 3],
                ]));
                offset += 4;
            }
            let heartbeat = values
                .chunks(2)
                .find(|pair| pair.first() == Some(&HEARTBEAT_KEY))
                .and_then(|pair| pair.get(1))
                .copied()
                .unwrap_or(0);
            format!("SET_OPTIONS heartbeat={heartbeat} raw={values:?}")
        }
        "DKDN" | "DKUP" | "DKRP" if payload.len() >= 10 => {
            let key = u16::from_be_bytes([payload[4], payload[5]]);
            let mask = u16::from_be_bytes([payload[6], payload[7]]);
            let tag = if code == "DKDN" { "KEY_DOWN" } else if code == "DKUP" { "KEY_UP" } else { "KEY_REPEAT" };
            format!("{tag} key={key} mask={mask}")
        }
        "QINF" => "QUERY_INFO".into(),
        "CIAK" => "INFO_ACK".into(),
        "CALV" => "KEEPALIVE".into(),
        "CNOP" => "NOOP".into(),
        "CBYE" => "CLOSE".into(),
        "DCLP" if payload.len() >= 10 => {
            let size = u32::from_be_bytes([payload[10], payload[11], payload[12], payload[13]]) as usize;
            format!("CLIPBOARD bytes={size}")
        }
        other => format!("{other} ({} bytes)", payload.len()),
    }
}

#[tokio::main]
async fn main() -> Result<()> {
    let args = parse_args();
    let (certs, key, own_fingerprint) = load_identity()?;
    let mut log = std::fs::File::create(&args.log)
        .with_context(|| format!("create log {}", args.log.display()))?;
    let started = Instant::now();
    let mut emit = |log: &mut std::fs::File, line: &str| {
        let line = format!("{:>7.0}ms {line}\n", started.elapsed().as_millis());
        let _ = std::io::stdout().write_all(line.as_bytes());
        let _ = log.write_all(line.as_bytes());
        let _ = log.flush();
    };
    emit(&mut log, &format!(
        "START name={} keepalive={} own_fp={}",
        args.name,
        args.keepalive,
        hex::encode(own_fingerprint)
    ));

    let provider = Arc::new(rustls::crypto::ring::default_provider());
    let verifier = Arc::new(PinnedVerifier {
        trusted: vec![own_fingerprint],
        provider: provider.clone(),
    });
    let config = rustls::ClientConfig::builder_with_provider(provider)
        .with_safe_default_protocol_versions()?
        .dangerous()
        .with_custom_certificate_verifier(verifier)
        .with_client_auth_cert(certs, key)
        .context("build client TLS config")?;

    let tcp = TcpStream::connect(("127.0.0.1", args.port))
        .await
        .context("connect server")?;
    tcp.set_nodelay(true).ok();
    let connector = TlsConnector::from(Arc::new(config));
    let name = ServerName::try_from("inputleap".to_string())?;
    let mut stream = connector.connect(name, tcp).await.context("TLS handshake")?;
    emit(&mut log, "TLS_READY");

    let deadline = tokio::time::Instant::now() + Duration::from_secs(args.seconds);
    let mut buffer = Vec::<u8>::new();
    let mut chunk = [0u8; 8192];
    loop {
        let read = tokio::time::timeout_at(deadline, stream.read(&mut chunk)).await;
        let count = match read {
            Err(_) => {
                emit(&mut log, "TIMEOUT");
                break;
            }
            Ok(Ok(0)) => {
                emit(&mut log, "EOF");
                break;
            }
            Ok(Ok(count)) => count,
            Ok(Err(error)) => {
                emit(&mut log, &format!("READ_ERROR {error}"));
                break;
            }
        };
        buffer.extend_from_slice(&chunk[..count]);
        loop {
            if buffer.len() < 4 {
                break;
            }
            let length = u32::from_be_bytes([buffer[0], buffer[1], buffer[2], buffer[3]]) as usize;
            if buffer.len() < 4 + length {
                break;
            }
            let payload = buffer[4..4 + length].to_vec();
            buffer.drain(..4 + length);
            let code = code_of(&payload);
            emit(&mut log, &describe(&payload));
            match code.as_str() {
                "HELLO" => {
                    stream.write_all(&hello_back(&args.name)).await?;
                }
                "QINF" => {
                    stream.write_all(&info_message()).await?;
                }
                "CALV" => {
                    if args.keepalive {
                        stream.write_all(&simple(b"CALV")).await?;
                        stream.write_all(&simple(b"CNOP")).await?;
                    }
                }
                "CBYE" => {
                    emit(&mut log, "SERVER_CLOSED");
                    return Ok(());
                }
                _ => {}
            }
        }
    }
    Ok(())
}
