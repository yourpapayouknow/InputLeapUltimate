use anyhow::{anyhow, Context, Result};
use rustls::client::danger::{HandshakeSignatureValid, ServerCertVerified, ServerCertVerifier};
use rustls::pki_types::{CertificateDer, ServerName, UnixTime};
use rustls::server::danger::{ClientCertVerified, ClientCertVerifier};
use rustls::DistinguishedName;
use rustls::{DigitallySignedStruct, Error as RustlsError, SignatureScheme};
use sha2::{Digest, Sha256};
use std::fmt;
use std::io::BufReader;
use std::path::Path;
use std::sync::Arc;

/// 控制通道流：TLS 或明文 TCP（关闭 TLS 时避免握手开销）。
pub enum ControlStream {
    Plain(tokio::net::TcpStream),
    ServerTls(tokio_rustls::server::TlsStream<tokio::net::TcpStream>),
    ClientTls(tokio_rustls::client::TlsStream<tokio::net::TcpStream>),
}

impl tokio::io::AsyncRead for ControlStream {
    fn poll_read(
        self: std::pin::Pin<&mut Self>,
        cx: &mut std::task::Context<'_>,
        buf: &mut tokio::io::ReadBuf<'_>,
    ) -> std::task::Poll<std::io::Result<()>> {
        match self.get_mut() {
            ControlStream::Plain(stream) => std::pin::Pin::new(stream).poll_read(cx, buf),
            ControlStream::ServerTls(stream) => std::pin::Pin::new(stream).poll_read(cx, buf),
            ControlStream::ClientTls(stream) => std::pin::Pin::new(stream).poll_read(cx, buf),
        }
    }
}

impl tokio::io::AsyncWrite for ControlStream {
    fn poll_write(
        self: std::pin::Pin<&mut Self>,
        cx: &mut std::task::Context<'_>,
        buf: &[u8],
    ) -> std::task::Poll<std::io::Result<usize>> {
        match self.get_mut() {
            ControlStream::Plain(stream) => std::pin::Pin::new(stream).poll_write(cx, buf),
            ControlStream::ServerTls(stream) => std::pin::Pin::new(stream).poll_write(cx, buf),
            ControlStream::ClientTls(stream) => std::pin::Pin::new(stream).poll_write(cx, buf),
        }
    }

    fn poll_flush(
        self: std::pin::Pin<&mut Self>,
        cx: &mut std::task::Context<'_>,
    ) -> std::task::Poll<std::io::Result<()>> {
        match self.get_mut() {
            ControlStream::Plain(stream) => std::pin::Pin::new(stream).poll_flush(cx),
            ControlStream::ServerTls(stream) => std::pin::Pin::new(stream).poll_flush(cx),
            ControlStream::ClientTls(stream) => std::pin::Pin::new(stream).poll_flush(cx),
        }
    }

    fn poll_shutdown(
        self: std::pin::Pin<&mut Self>,
        cx: &mut std::task::Context<'_>,
    ) -> std::task::Poll<std::io::Result<()>> {
        match self.get_mut() {
            ControlStream::Plain(stream) => std::pin::Pin::new(stream).poll_shutdown(cx),
            ControlStream::ServerTls(stream) => std::pin::Pin::new(stream).poll_shutdown(cx),
            ControlStream::ClientTls(stream) => std::pin::Pin::new(stream).poll_shutdown(cx),
        }
    }
}

pub struct Identity {
    pub certs: Vec<CertificateDer<'static>>,
    pub key: rustls::pki_types::PrivateKeyDer<'static>,
    pub fingerprint: [u8; 32],
}

fn constant_time_equal(left: &[u8], right: &[u8]) -> bool {
    if left.len() != right.len() {
        return false;
    }
    let mut difference = 0u8;
    for (a, b) in left.iter().zip(right) {
        difference |= a ^ b;
    }
    difference == 0
}

pub fn read_fingerprints(path: &Path) -> Result<Vec<[u8; 32]>> {
    let contents = std::fs::read_to_string(path)
        .with_context(|| format!("read fingerprints {}", path.display()))?;
    let mut result = Vec::new();
    for line in contents.lines() {
        let parts: Vec<&str> = line.split(':').collect();
        if parts.len() == 3 && parts[0] == "v2" && parts[1] == "sha256" {
            if let Ok(bytes) = hex::decode(parts[2]) {
                if bytes.len() == 32 {
                    let mut value = [0u8; 32];
                    value.copy_from_slice(&bytes);
                    result.push(value);
                }
            }
        }
    }
    if result.is_empty() {
        return Err(anyhow!(
            "no valid SHA-256 fingerprint in {}",
            path.display()
        ));
    }
    Ok(result)
}

pub fn load_identity(pem_path: &Path) -> Result<Identity> {
    let data =
        std::fs::read(pem_path).with_context(|| format!("read PEM {}", pem_path.display()))?;
    let mut cert_reader = BufReader::new(std::io::Cursor::new(&data));
    let certs: Vec<CertificateDer<'static>> = rustls_pemfile::certs(&mut cert_reader)
        .collect::<Result<Vec<_>, _>>()
        .context("parse PEM certificates")?;
    if certs.is_empty() {
        return Err(anyhow!("no certificate in {}", pem_path.display()));
    }
    let mut key_reader = BufReader::new(std::io::Cursor::new(&data));
    let key = rustls_pemfile::private_key(&mut key_reader)
        .context("parse PEM key")?
        .ok_or_else(|| anyhow!("no private key in {}", pem_path.display()))?;
    let fingerprint: [u8; 32] = Sha256::digest(certs[0].as_ref()).into();
    Ok(Identity {
        certs,
        key,
        fingerprint,
    })
}

fn fingerprint_of(cert: &CertificateDer<'_>) -> [u8; 32] {
    Sha256::digest(cert.as_ref()).into()
}

#[allow(deprecated)]
fn provider() -> Arc<rustls::crypto::CryptoProvider> {
    Arc::new(rustls::crypto::ring::default_provider())
}

struct PinnedServerVerifier {
    trusted: Vec<[u8; 32]>,
    provider: Arc<rustls::crypto::CryptoProvider>,
}

impl fmt::Debug for PinnedServerVerifier {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        formatter.debug_struct("PinnedServerVerifier").finish()
    }
}

impl ServerCertVerifier for PinnedServerVerifier {
    fn verify_server_cert(
        &self,
        end_entity: &CertificateDer<'_>,
        _intermediates: &[CertificateDer<'_>],
        _server_name: &ServerName<'_>,
        _ocsp_response: &[u8],
        _now: UnixTime,
    ) -> Result<ServerCertVerified, RustlsError> {
        let actual = fingerprint_of(end_entity);
        if self
            .trusted
            .iter()
            .any(|expected| constant_time_equal(&actual, expected))
        {
            Ok(ServerCertVerified::assertion())
        } else {
            Err(RustlsError::General(
                "untrusted InputLeap server certificate".into(),
            ))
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

struct PinnedClientVerifier {
    trusted: Vec<[u8; 32]>,
    provider: Arc<rustls::crypto::CryptoProvider>,
}

impl fmt::Debug for PinnedClientVerifier {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        formatter.debug_struct("PinnedClientVerifier").finish()
    }
}

impl ClientCertVerifier for PinnedClientVerifier {
    fn root_hint_subjects(&self) -> &[DistinguishedName] {
        &[]
    }

    fn verify_client_cert(
        &self,
        end_entity: &CertificateDer<'_>,
        _intermediates: &[CertificateDer<'_>],
        _now: UnixTime,
    ) -> Result<ClientCertVerified, RustlsError> {
        let actual = fingerprint_of(end_entity);
        if self
            .trusted
            .iter()
            .any(|expected| constant_time_equal(&actual, expected))
        {
            Ok(ClientCertVerified::assertion())
        } else {
            Err(RustlsError::General(
                "untrusted InputLeap client certificate".into(),
            ))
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

    fn offer_client_auth(&self) -> bool {
        true
    }

    fn client_auth_mandatory(&self) -> bool {
        true
    }
}

fn client_config(
    identity: Identity,
    trusted: Vec<[u8; 32]>,
    tls13_only: bool,
    alpn: Option<Vec<Vec<u8>>>,
) -> Result<rustls::ClientConfig> {
    let provider = provider();
    let builder = rustls::ClientConfig::builder_with_provider(provider.clone());
    let builder = if tls13_only {
        builder.with_protocol_versions(&[&rustls::version::TLS13])?
    } else {
        builder.with_safe_default_protocol_versions()?
    };
    let mut config = builder
        .dangerous()
        .with_custom_certificate_verifier(Arc::new(PinnedServerVerifier { trusted, provider }))
        .with_client_auth_cert(identity.certs, identity.key)
        .context("build TLS client identity")?;
    if let Some(alpn) = alpn {
        config.alpn_protocols = alpn;
    }
    Ok(config)
}

fn server_config(
    identity: Identity,
    trusted: Vec<[u8; 32]>,
    tls13_only: bool,
    alpn: Option<Vec<Vec<u8>>>,
) -> Result<rustls::ServerConfig> {
    let provider = provider();
    let builder = rustls::ServerConfig::builder_with_provider(provider.clone());
    let builder = if tls13_only {
        builder.with_protocol_versions(&[&rustls::version::TLS13])?
    } else {
        builder.with_safe_default_protocol_versions()?
    };
    let mut config = builder
        .with_client_cert_verifier(Arc::new(PinnedClientVerifier { trusted, provider }))
        .with_single_cert(identity.certs, identity.key)
        .context("build TLS server identity")?;
    if let Some(alpn) = alpn {
        config.alpn_protocols = alpn;
    }
    Ok(config)
}

pub fn control_client_config(
    identity: Identity,
    trusted: Vec<[u8; 32]>,
) -> Result<Arc<rustls::ClientConfig>> {
    Ok(Arc::new(client_config(identity, trusted, false, None)?))
}

pub fn control_server_config(
    identity: Identity,
    trusted: Vec<[u8; 32]>,
) -> Result<Arc<rustls::ServerConfig>> {
    Ok(Arc::new(server_config(identity, trusted, false, None)?))
}

pub fn quic_client_config(
    identity: Identity,
    trusted: Vec<[u8; 32]>,
) -> Result<rustls::ClientConfig> {
    client_config(
        identity,
        trusted,
        true,
        Some(vec![b"inputleap-file".to_vec()]),
    )
}

pub fn quic_server_config(
    identity: Identity,
    trusted: Vec<[u8; 32]>,
) -> Result<rustls::ServerConfig> {
    server_config(
        identity,
        trusted,
        true,
        Some(vec![b"inputleap-file".to_vec()]),
    )
}

pub fn server_name(host: &str) -> Result<ServerName<'static>> {
    ServerName::try_from(host.to_string()).map_err(|_| anyhow!("invalid server name {host}"))
}
