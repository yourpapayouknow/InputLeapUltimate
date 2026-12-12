use anyhow::{Context, Result};
use il_proto::{
    ClipboardSnapshot, FileClipboardMessage, Message, PacketStreamFilter,
};
use std::collections::HashMap;
use std::path::PathBuf;
use std::sync::Arc;
use std::time::{Duration, Instant};
use tokio::io::{AsyncReadExt, AsyncWriteExt, ReadHalf, WriteHalf};
use tokio::net::TcpListener;
use tokio::sync::broadcast;
use tokio::sync::mpsc::{unbounded_channel, UnboundedSender};
use tokio::sync::watch;
use tokio::sync::Mutex;
use tokio_rustls::TlsAcceptor;
use uuid::Uuid;

use crate::capture::{self, CapturedEvent};
use crate::clipboard::{self, LocalFileOffer};
use crate::input::{self, DesktopBounds};
use crate::ipc;
use crate::quic::ReceivedFile;
use crate::session::{
    clipboard_snapshot, expire_incoming, handle_received_file, handle_remote_offer,
    cancel_incoming, next_pull, remote_cancel, spawn_send_requested, unsatisfied_request, IncomingOffer,
};
use crate::settings::{settings_path, Settings};
use crate::tls;

const HEARTBEAT_KEY: u32 = 0x4841_5254;

fn log(message: &str) {
    crate::log(message);
}

fn ssl_directory() -> PathBuf {
    settings_path()
        .parent()
        .map(|parent| parent.join("SSL"))
        .unwrap_or_else(|| PathBuf::from("SSL"))
}

type PeerWriter = Arc<Mutex<WriteHalf<tls::ControlStream>>>;
type PeerReader = ReadHalf<tls::ControlStream>;

struct Peer {
    name: String,
    host: String,
    width: i32,
    height: i32,
    minor: Option<u16>,
    writer: PeerWriter,
    last_seen: Instant,
    initialized: bool,
    stop: watch::Sender<()>,
}

enum ServerEvent {
    Connected {
        id: Uuid,
        host: String,
        writer: PeerWriter,
        stop: watch::Sender<()>,
    },
    Message {
        id: Uuid,
        message: Message,
    },
    Closed {
        id: Uuid,
    },
}

#[derive(Clone)]
struct Layout {
    local: String,
    grid: Vec<Vec<Option<String>>>,
}

impl Layout {
    fn from_settings(settings: &Settings) -> Self {
        let local = settings.screen_name();
        Self {
            local,
            grid: settings.effective_grid(),
        }
    }

    fn contains_name(&self, name: &str) -> bool {
        self.grid
            .iter()
            .flatten()
            .flatten()
            .any(|value| value.eq_ignore_ascii_case(name))
    }

    fn neighbor(&self, name: &str, dx: i32, dy: i32) -> Option<String> {
        for (row, values) in self.grid.iter().enumerate() {
            for (column, value) in values.iter().enumerate() {
                if value
                    .as_deref()
                    .map(|value| value.eq_ignore_ascii_case(name))
                    != Some(true)
                {
                    continue;
                }
                let target_row = row as i32 + dy;
                let target_column = column as i32 + dx;
                if target_row < 0 || target_column < 0 {
                    return None;
                }
                return self
                    .grid
                    .get(target_row as usize)
                    .and_then(|values| values.get(target_column as usize))
                    .cloned()
                    .flatten();
            }
        }
        None
    }
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum ScreenEdge {
    Left,
    Right,
    Up,
    Down,
}

impl ScreenEdge {
    fn delta(self) -> (i32, i32) {
        match self {
            Self::Left => (-1, 0),
            Self::Right => (1, 0),
            Self::Up => (0, -1),
            Self::Down => (0, 1),
        }
    }
}

#[derive(Clone, Copy)]
struct DeadCorners {
    top_left: bool,
    top_right: bool,
    bottom_left: bool,
    bottom_right: bool,
    size: i32,
}

impl DeadCorners {
    fn from_settings(settings: &Settings) -> Self {
        Self {
            top_left: settings.dead_corner_top_left,
            top_right: settings.dead_corner_top_right,
            bottom_left: settings.dead_corner_bottom_left,
            bottom_right: settings.dead_corner_bottom_right,
            size: settings.dead_corner_size as i32,
        }
    }

    fn contains(&self, x: i32, y: i32, bounds: DesktopBounds) -> bool {
        if self.size <= 0 {
            return false;
        }
        let lx = x - bounds.x;
        let ly = y - bounds.y;
        let width = bounds.width.max(1);
        let height = bounds.height.max(1);
        let left = lx < self.size;
        let right = lx >= width - self.size;
        let top = ly < self.size;
        let bottom = ly >= height - self.size;
        (self.top_left && left && top)
            || (self.top_right && right && top)
            || (self.bottom_left && left && bottom)
            || (self.bottom_right && right && bottom)
    }
}

struct WaitRequest {
    origin: Option<Uuid>,
    source_name: String,
    source_is_local: bool,
    source_size: (i32, i32),
    source_point: (i32, i32),
    edge: ScreenEdge,
    mask: u16,
}

// Port of the upstream PrimaryScreen switch-delay / double-tap state machine.
struct SwitchControl {
    two_tap_delay: Duration,
    wait_delay: Duration,
    engaged: bool,
    armed: bool,
    timer: Instant,
    direction: Option<ScreenEdge>,
    wait: Option<WaitRequest>,
    wait_deadline: Instant,
    x_delta: i32,
    y_delta: i32,
    x_delta2: i32,
    y_delta2: i32,
    last_point: Option<(i32, i32)>,
}

impl SwitchControl {
    fn from_settings(settings: &Settings) -> Self {
        let two_tap_delay = if settings.switch_on_double_tap {
            Duration::from_millis(settings.switch_on_double_tap_ms.min(60_000) as u64)
        } else {
            Duration::ZERO
        };
        let wait_delay = if settings.switch_after_waiting {
            Duration::from_millis(settings.switch_after_waiting_ms.min(60_000) as u64)
        } else {
            Duration::ZERO
        };
        Self {
            two_tap_delay,
            wait_delay,
            engaged: false,
            armed: false,
            timer: Instant::now(),
            direction: None,
            wait: None,
            wait_deadline: Instant::now(),
            x_delta: 0,
            y_delta: 0,
            x_delta2: 0,
            y_delta2: 0,
            last_point: None,
        }
    }

    fn note_delta(&mut self, dx: i32, dy: i32) {
        self.x_delta2 = self.x_delta;
        self.y_delta2 = self.y_delta;
        self.x_delta = dx;
        self.y_delta = dy;
    }

    fn track(&mut self, point: (i32, i32)) {
        if let Some(previous) = self.last_point {
            self.note_delta(point.0 - previous.0, point.1 - previous.1);
        }
        self.last_point = Some(point);
    }

    fn note_inside(&mut self, point: (i32, i32), size: (i32, i32)) {
        if !self.engaged {
            return;
        }
        if self.timer.elapsed() > self.two_tap_delay {
            self.engaged = false;
            self.armed = false;
            self.direction = None;
            return;
        }
        const TAP_ZONE: i32 = 30;
        let inside = point.0 >= TAP_ZONE
            && point.0 < size.0 - TAP_ZONE
            && point.1 >= TAP_ZONE
            && point.1 < size.1 - TAP_ZONE;
        if self.armed || !inside {
            return;
        }
        self.armed = match self.direction {
            Some(ScreenEdge::Left) => self.x_delta > 0 && self.x_delta2 > 0,
            Some(ScreenEdge::Right) => self.x_delta < 0 && self.x_delta2 < 0,
            Some(ScreenEdge::Up) => self.y_delta > 0 && self.y_delta2 > 0,
            Some(ScreenEdge::Down) => self.y_delta < 0 && self.y_delta2 < 0,
            None => false,
        };
    }

    fn stop_wait(&mut self) {
        self.wait = None;
    }

    fn allow(
        &mut self,
        edge: ScreenEdge,
        origin: Option<Uuid>,
        source_name: &str,
        source_size: (i32, i32),
        source_point: (i32, i32),
        mask: u16,
    ) -> bool {
        let is_new = self.direction != Some(edge);
        if is_new {
            self.direction = Some(edge);
        }
        let mut prevent = false;
        let mut allow_now = false;
        if self.two_tap_delay > Duration::ZERO {
            if is_new
                || !self.engaged
                || !(self.armed && self.timer.elapsed() <= self.two_tap_delay)
            {
                prevent = true;
                self.engaged = true;
                self.armed = false;
                self.timer = Instant::now();
            } else {
                allow_now = true;
            }
        }
        if !allow_now && self.wait_delay > Duration::ZERO {
            if is_new || self.wait.is_none() {
                self.wait_deadline = Instant::now() + self.wait_delay;
                self.wait = Some(WaitRequest {
                    origin,
                    source_name: source_name.to_string(),
                    source_is_local: origin.is_none(),
                    source_size,
                    source_point,
                    edge,
                    mask,
                });
            }
            prevent = true;
        }
        if allow_now {
            self.engaged = false;
            self.armed = false;
            self.stop_wait();
        }
        !prevent
    }
}

#[derive(Default)]
struct ScreenSaverSync {
    active: bool,
    saved_name: Option<String>,
    saved_x: i32,
    saved_y: i32,
}

fn edge_direction(
    x: i32,
    y: i32,
    bounds: DesktopBounds,
    outside_only: bool,
    corners: &DeadCorners,
) -> Option<(i32, i32, ScreenEdge)> {
    if corners.contains(x, y, bounds) {
        return None;
    }
    let max_x = bounds.x + bounds.width - 1;
    let max_y = bounds.y + bounds.height - 1;
    let left = if outside_only {
        x < bounds.x
    } else {
        x <= bounds.x
    };
    let right = if outside_only { x > max_x } else { x >= max_x };
    let up = if outside_only {
        y < bounds.y
    } else {
        y <= bounds.y
    };
    let down = if outside_only { y > max_y } else { y >= max_y };
    if left {
        return Some((-1, 0, ScreenEdge::Left));
    }
    if right {
        return Some((1, 0, ScreenEdge::Right));
    }
    if up {
        return Some((0, -1, ScreenEdge::Up));
    }
    if down {
        return Some((0, 1, ScreenEdge::Down));
    }
    None
}

fn mapped_entry(
    edge: ScreenEdge,
    x: i32,
    y: i32,
    source: (i32, i32),
    target: (i32, i32),
) -> (i32, i32) {
    let x_fraction = if source.0 > 1 {
        (x as f64 / (source.0 - 1) as f64).clamp(0.0, 1.0)
    } else {
        0.0
    };
    let y_fraction = if source.1 > 1 {
        (y as f64 / (source.1 - 1) as f64).clamp(0.0, 1.0)
    } else {
        0.0
    };
    let scaled = |fraction: f64, length: i32| {
        if length > 1 {
            (fraction * (length - 1) as f64).round() as i32
        } else {
            0
        }
    };
    match edge {
        ScreenEdge::Left => (target.0 - 1, scaled(y_fraction, target.1)),
        ScreenEdge::Right => (0, scaled(y_fraction, target.1)),
        ScreenEdge::Up => (scaled(x_fraction, target.0), target.1 - 1),
        ScreenEdge::Down => (scaled(x_fraction, target.0), 0),
    }
}

async fn send(writer: &PeerWriter, message: &Message) {
    let data = message.encode_framed();
    let mut writer = writer.lock().await;
    let _ = writer.write_all(&data).await;
}

fn remove_peer(peers: &mut HashMap<Uuid, Peer>, id: Uuid) -> Option<Peer> {
    let peer = peers.remove(&id)?;
    let _ = peer.stop.send(());
    Some(peer)
}

fn single_peer(peers: &HashMap<Uuid, Peer>) -> Option<(Uuid, &Peer)> {
    if peers.len() == 1 {
        peers.iter().next().map(|(id, peer)| (*id, peer))
    } else {
        None
    }
}

pub async fn run_server(
    settings: Settings,
    mut quic_rx: broadcast::Receiver<ReceivedFile>,
    mut capture_rx: broadcast::Receiver<CapturedEvent>,
) -> Result<()> {
    let acceptor = if settings.use_tls {
        let ssl = ssl_directory();
        let identity = tls::load_identity(&ssl.join("InputLeap.pem"))?;
        let trusted_clients =
            tls::read_fingerprints(&ssl.join("Fingerprints").join("TrustedClients.txt"))?;
        Some(TlsAcceptor::from(tls::control_server_config(
            identity,
            trusted_clients,
        )?))
    } else {
        None
    };
    let listen_address = if settings.network_address.trim().is_empty() {
        "0.0.0.0".to_string()
    } else {
        settings.network_address.trim().to_string()
    };
    let listener = TcpListener::bind((listen_address.as_str(), settings.port))
        .await
        .with_context(|| format!("bind server port {}", settings.port))?;
    log(&format!(
        "server: listening on {}:{}",
        listen_address, settings.port
    ));
    ipc::clear_error();

    let (events_tx, mut events_rx) = unbounded_channel();
    let accept_guard = AbortOnDrop(tokio::spawn(accept_loop(listener, acceptor, events_tx)));

    let layout = Layout::from_settings(&settings);
    let dead_corners = DeadCorners::from_settings(&settings);
    let mut switch = SwitchControl::from_settings(&settings);
    let mut cursor_locked = false;
    let mut saver = ScreenSaverSync::default();
    let heartbeat_ms: u64 = if settings.check_clients_every {
        (settings.check_clients_every_ms as u64).clamp(500, 60_000)
    } else {
        5000
    };
    let stale_after = Duration::from_millis((heartbeat_ms * 3).max(3000));
    let (hotkey_tx, mut hotkey_rx) = tokio::sync::mpsc::unbounded_channel::<u32>();
    crate::set_hotkey_sender(hotkey_tx);
    let mut peers: HashMap<Uuid, Peer> = HashMap::new();
    let mut active: Option<Uuid> = None;
    let mut active_x: i32 = 0;
    let mut active_y: i32 = 0;
    let mut enter_sequence: u32 = 0;
    let mut clip_events = clipboard::subscribe();
    let mut local_files: HashMap<Uuid, LocalFileOffer> = HashMap::new();
    let mut incoming: HashMap<Uuid, IncomingOffer> = HashMap::new();
    let mut local_bounds = DesktopBounds::current();
    let mut heartbeat = tokio::time::interval(Duration::from_millis(heartbeat_ms));
    heartbeat.set_missed_tick_behavior(tokio::time::MissedTickBehavior::Skip);
    let mut screensaver_tick = tokio::time::interval(Duration::from_millis(500));
    let mut clipboard_tick = tokio::time::interval(Duration::from_millis(200));

    let _accept_guard = accept_guard;
    loop {
        let wait_deadline = switch
            .wait
            .as_ref()
            .map(|_| tokio::time::Instant::from_std(switch.wait_deadline));
        tokio::select! {
            event = events_rx.recv() => {
                let Some(event) = event else { return Ok(()) };
                match event {
                    ServerEvent::Connected { id, host, writer, stop } => {
                        log(&format!("server: client {host} connected"));
                        peers.insert(id, Peer {
                            name: String::new(),
                            host,
                            width: 1920,
                            height: 1080,
                            minor: None,
                            writer,
                            last_seen: Instant::now(),
                            initialized: false,
                            stop,
                        });
                    }
                    ServerEvent::Message { id, message } => {
                        handle_message(
                            &settings, &layout, &mut peers, &mut active,
                            &mut local_files, &mut incoming, id, message,
                        ).await;
                    }
                    ServerEvent::Closed { id } => {
                        remove_peer(&mut peers, id);
                        if active == Some(id) {
                            active = None;
                            capture::release_remote();
                        }
                        log(&format!("server: client {id} disconnected"));
                    }
                }
            }
            event = capture_rx.recv() => {
                match event {
                    Ok(event) => handle_capture(
                        &layout, local_bounds, dead_corners, &settings, &mut switch, cursor_locked,
                        &mut peers, &mut active, &mut active_x, &mut active_y,
                        &mut enter_sequence, event,
                    ).await,
                    Err(broadcast::error::RecvError::Lagged(count)) => {
                        log(&format!("server: dropped {count} capture event(s)"));
                    }
                    Err(broadcast::error::RecvError::Closed) => return Ok(()),
                }
            }
            index = hotkey_rx.recv() => {
                if let Some(index) = index {
                    let actions = settings
                        .hotkeys
                        .get(index as usize)
                        .map(|hotkey| hotkey.actions.clone())
                        .unwrap_or_default();
                    if actions.is_empty() {
                        log(&format!("server: hotkey {index} has no actions"));
                    }
                    for action in actions {
                        execute_hotkey_action(
                            &action, &layout, local_bounds, &settings, &mut peers, &mut active,
                            &mut active_x, &mut active_y, &mut enter_sequence, &mut cursor_locked,
                        ).await;
                    }
                }
            }
            (source, message) = next_pull(&mut incoming) => {
                if let Some(peer) = source.and_then(|id| peers.get(&id)) {
                    if let Some(message) = message {
                        send(&peer.writer, &message).await;
                    }
                } else {
                    incoming.clear();
                }
            }
            event = quic_rx.recv() => {
                match event {
                    Ok(file) => {
                        if let Err(error) = handle_received_file(file, &mut incoming).await {
                            log(&format!("server: file event failed: {error:#}"));
                        }
                    }
                    Err(broadcast::error::RecvError::Lagged(count)) => {
                        log(&format!("server: dropped {count} QUIC event(s)"));
                    }
                    Err(broadcast::error::RecvError::Closed) => return Ok(()),
                }
            }
            _ = heartbeat.tick() => {
                let now = Instant::now();
                let stale: Vec<Uuid> = peers.iter()
                    .filter(|(_, peer)| peer.minor.is_some() && now.duration_since(peer.last_seen) > stale_after)
                    .map(|(id, _)| *id)
                    .collect();
                for id in stale {
                    remove_peer(&mut peers, id);
                    if active == Some(id) {
                        active = None;
                        capture::release_remote();
                    }
                }
                let targets: Vec<(Uuid, PeerWriter)> = peers.iter()
                    .filter(|(_, peer)| peer.minor.is_some())
                    .map(|(id, peer)| (*id, peer.writer.clone()))
                    .collect();
                for (_, writer) in targets {
                    send(&writer, &Message::KeepAlive).await;
                }
            }
            _ = tokio::time::sleep_until(wait_deadline.unwrap_or_else(|| {
                tokio::time::Instant::now() + Duration::from_secs(3600)
            })), if wait_deadline.is_some() => {
                if let Some(request) = switch.wait.take() {
                    let still_valid = match request.origin {
                        None => active.is_none(),
                        Some(origin) => active == Some(origin),
                    };
                    if still_valid {
                        switch_to_neighbor(
                            &request.source_name, request.source_is_local, request.source_size,
                            request.source_point, request.edge, request.mask, &layout, local_bounds,
                            &mut peers, &mut active, &mut active_x, &mut active_y,
                            &mut enter_sequence, !settings.dont_take_foreground_window,
                        ).await;
                    }
                }
            }
            _ = screensaver_tick.tick() => {
                if settings.synchronize_screensavers {
                    let active_now = crate::screensaver::active();
                    if active_now != saver.active {
                        saver.active = active_now;
                        let message = Message::Screensaver {
                            on: if active_now { 1 } else { 0 },
                        };
                        let writers: Vec<PeerWriter> = peers
                            .values()
                            .filter(|peer| peer.initialized)
                            .map(|peer| peer.writer.clone())
                            .collect();
                        for writer in writers {
                            send(&writer, &message).await;
                        }
                        if active_now {
                            saver.saved_name = active
                                .and_then(|current| peers.get(&current))
                                .map(|peer| peer.name.clone());
                            saver.saved_x = active_x;
                            saver.saved_y = active_y;
                            if let Some(previous_writer) = active
                                .and_then(|previous| peers.get(&previous))
                                .map(|peer| peer.writer.clone())
                            {
                                send(&previous_writer, &Message::Leave).await;
                            }
                            active = None;
                            let center = capture::primary_center();
                            capture::enter(center.0, center.1);
                            log("server: screensaver on, returning local");
                        } else {
                            if active.is_none() {
                                if let Some(name) = saver.saved_name.take() {
                                    let target = peers
                                        .iter()
                                        .find(|(_, peer)| {
                                            peer.name.eq_ignore_ascii_case(&name) && peer.initialized
                                        })
                                        .map(|(id, peer)| {
                                            (*id, peer.writer.clone(), (peer.width, peer.height))
                                        });
                                    if let Some((target_id, target_writer, target_size)) = target {
                                        let zone = 30.min(target_size.0 / 2).min(target_size.1 / 2);
                                        let x = saver
                                            .saved_x
                                            .clamp(zone, (target_size.0 - 1 - zone).max(zone));
                                        let y = saver
                                            .saved_y
                                            .clamp(zone, (target_size.1 - 1 - zone).max(zone));
                                        enter_sequence = enter_sequence.wrapping_add(1);
                                        send(
                                            &target_writer,
                                            &Message::Enter {
                                                x: x as u16,
                                                y: y as u16,
                                                seq_num: enter_sequence,
                                                mask: 0,
                                            },
                                        )
                                        .await;
                                        active = Some(target_id);
                                        active_x = x;
                                        active_y = y;
                                        let center = capture::primary_center();
                                        capture::leave(center.0, center.1);
                                        log("server: screensaver off, restoring screen");
                                    }
                                }
                            }
                            saver.saved_name = None;
                        }
                    }
                }
            }
            _ = clipboard_tick.tick() => {
                // 断开的来源不能继续响应文件请求。
                incoming.retain(|_, entry| entry.peer.is_some_and(|id| peers.contains_key(&id)));
                expire_incoming(&mut incoming, Duration::from_secs(24 * 60 * 60)).await;
                if input::take_display_change() {
                    local_bounds = DesktopBounds::current();
                    if active.is_some() {
                        let center = capture::primary_center();
                        capture::leave(center.0, center.1);
                    } else {
                        capture::refresh_position();
                    }
                    log(&format!(
                        "server: display changed {}x{}",
                        local_bounds.width, local_bounds.height
                    ));
                }
                while let Ok(clipboard::ClipboardEvent::Local(local)) = clip_events.try_recv() {
                    let target = active.or_else(|| single_peer(&peers).map(|(id, _)| id));
                    cancel_remote(&peers, &mut incoming).await;
                    /* 只保留最近两个 offer：服务端可同时服务多个 peer，留一个旧的
                     * 避免切换瞬间打断正在进行的粘贴，同时限制 local_files 增长。*/
                    while local_files.len() >= 2 {
                        if let Some(oldest) = local_files.keys().copied().next() {
                            local_files.remove(&oldest);
                        } else {
                            break;
                        }
                    }
                    if settings.file_transfer_enabled {
                        if let Some(files) = &local.files {
                            local_files.insert(files.offer.id, LocalFileOffer {
                                offer: files.offer.clone(),
                                paths: files.paths.clone(),
                            });
                        }
                    }
                    if let Some(target) = target {
                        if let Some(peer) = peers.get(&target) {
                            if settings.clipboard_sharing_enabled {
                                send_local_clipboard(peer, &local.snapshot, local.files.as_ref(), settings.file_transfer_enabled, settings.clipboard_sharing_max_size as usize).await;
                            }
                        }
                    }
                }
            }
        }
        let ready = peers.values().filter(|peer| peer.initialized).count();
        ipc::server_state(peers.len(), ready);
    }
}

struct AbortOnDrop(tokio::task::JoinHandle<()>);

impl Drop for AbortOnDrop {
    fn drop(&mut self) {
        self.0.abort();
    }
}

async fn accept_loop(
    listener: TcpListener,
    acceptor: Option<TlsAcceptor>,
    events: UnboundedSender<ServerEvent>,
) {
    loop {
        let Ok((tcp, address)) = listener.accept().await else {
            continue;
        };
        let acceptor = acceptor.clone();
        let events = events.clone();
        tokio::spawn(async move {
            let stream = match acceptor {
                Some(acceptor) => match acceptor.accept(tcp).await {
                    Ok(stream) => tls::ControlStream::ServerTls(stream),
                    Err(error) => {
                        log(&format!("server: TLS accept failed: {error}"));
                        return;
                    }
                },
                None => tls::ControlStream::Plain(tcp),
            };
            let (reader, writer) = tokio::io::split(stream);
            let id = Uuid::new_v4();
            let writer = Arc::new(Mutex::new(writer));
            let (stop_tx, stop_rx) = watch::channel(());
            send(
                &writer,
                &Message::Hello {
                    major: 1,
                    minor: il_proto::PROTOCOL_MINOR,
                },
            )
            .await;
            if events
                .send(ServerEvent::Connected {
                    id,
                    host: address.ip().to_string(),
                    writer,
                    stop: stop_tx,
                })
                .is_err()
            {
                return;
            }
            read_loop(id, reader, events, stop_rx).await;
        });
    }
}

async fn read_loop(
    id: Uuid,
    mut reader: PeerReader,
    events: UnboundedSender<ServerEvent>,
    mut stop: watch::Receiver<()>,
) {
    let mut filter = PacketStreamFilter::new();
    let mut buffer = [0u8; 8192];
    loop {
        let read = tokio::select! {
            read = reader.read(&mut buffer) => read,
            _ = stop.changed() => break,
        };
        match read {
            Ok(0) | Err(_) => break,
            Ok(count) => {
                filter.append(&buffer[..count]);
                loop {
                    let payload = match filter.pop_next_packet() {
                        Ok(Some(payload)) => payload,
                        Ok(None) => break,
                        Err(_) => {
                            let _ = events.send(ServerEvent::Closed { id });
                            return;
                        }
                    };
                    let message = match Message::decode(&payload) {
                        Ok(message) => message,
                        Err(_) => {
                            let _ = events.send(ServerEvent::Closed { id });
                            return;
                        }
                    };
                    if events.send(ServerEvent::Message { id, message }).is_err() {
                        return;
                    }
                }
            }
        }
    }
    let _ = events.send(ServerEvent::Closed { id });
}

// 取消和下载始终发给发布清单的连接，即使用户已经切换屏幕。
async fn cancel_remote(peers: &HashMap<Uuid, Peer>, incoming: &mut HashMap<Uuid, IncomingOffer>) {
    if let Some(peer) = incoming.values().find_map(|e| e.peer).and_then(|id| peers.get(&id)) {
        let _ = cancel_incoming(&mut *peer.writer.lock().await, incoming).await;
    } else {
        incoming.clear();
    }
}

async fn send_local_clipboard(
    peer: &Peer,
    snapshot: &ClipboardSnapshot,
    files: Option<&LocalFileOffer>,
    files_enabled: bool,
    max_size: usize,
) {
    let minor = peer.minor.unwrap_or(0);
    let snapshot = clipboard_snapshot(snapshot, files_enabled);
    let files = if files_enabled { files } else { None };
    let within_limit = |data: &[u8]| max_size == 0 || data.len() <= max_size;
    if minor >= il_proto::ATOMIC_CLIPBOARD_MINOR {
        if let Ok(data) = il_proto::clipboard::encode(&snapshot, false) {
            if within_limit(&data) {
            send(
                &peer.writer,
                &Message::Clipboard {
                    id: 0,
                    seq_num: 0,
                    mark: 0,
                    data,
                },
            )
            .await;
            } else {
                log(&format!("server: clipboard {} bytes exceeds limit", data.len()));
            }
        }
    } else if minor == il_proto::FILE_CLIPBOARD_MINOR {
        if let Some(files) = files {
            if let Ok(data) = FileClipboardMessage::Offer(files.offer.clone()).encode() {
                send(&peer.writer, &Message::FileClipboard { data }).await;
            }
            if let Some(text) = &snapshot.text {
                let data = il_proto::clipboard::encode_text(text, true);
                if within_limit(&data) {
                    send(
                        &peer.writer,
                        &Message::Clipboard {
                            id: 0,
                            seq_num: 0,
                            mark: 0,
                            data,
                        },
                    )
                    .await;
                }
            }
        }
    } else if let Some(text) = &snapshot.text {
        let data = il_proto::clipboard::encode_text(text, false);
        if within_limit(&data) {
            send(
                &peer.writer,
                &Message::Clipboard {
                    id: 0,
                    seq_num: 0,
                    mark: 0,
                    data,
                },
            )
            .await;
        }
    }
}

#[allow(clippy::too_many_arguments)]
async fn handle_message(
    settings: &Settings,
    layout: &Layout,
    peers: &mut HashMap<Uuid, Peer>,
    active: &mut Option<Uuid>,
    local_files: &mut HashMap<Uuid, LocalFileOffer>,
    incoming: &mut HashMap<Uuid, IncomingOffer>,
    id: Uuid,
    message: Message,
) {
    let Some(writer) = peers.get(&id).map(|peer| peer.writer.clone()) else {
        return;
    };
    if let Some(peer) = peers.get_mut(&id) {
        peer.last_seen = Instant::now();
    }
    match message {
        Message::HelloBack {
            major,
            minor,
            client_name,
        } => {
            if major != 1 {
                remove_peer(peers, id);
                return;
            }
            let minor = minor.min(il_proto::PROTOCOL_MINOR);
            if let Some(peer) = peers.get_mut(&id) {
                peer.name = client_name;
                peer.minor = Some(minor);
            }
            let configured = peers
                .get(&id)
                .map(|peer| layout.contains_name(&peer.name))
                .unwrap_or(false);
            if settings.ignore_auto_config_clients && !configured {
                log(&format!("server: ignoring unconfigured client {id}"));
                remove_peer(peers, id);
                return;
            }
            send(&writer, &Message::QueryInfo).await;
            log(&format!("server: client {id} hello minor={minor}"));
        }
        Message::Info { w, h, .. } => {
            let first = if let Some(peer) = peers.get_mut(&id) {
                peer.width = w.max(1) as i32;
                peer.height = h.max(1) as i32;
                let first = !peer.initialized;
                peer.initialized = true;
                first
            } else {
                false
            };
            send(&writer, &Message::InfoAck).await;
            let heartbeat_ms: u32 = if settings.check_clients_every {
                settings.check_clients_every_ms.clamp(500, 60_000)
            } else {
                5000
            };
            send(
                &writer,
                &Message::SetOptions {
                    options: vec![HEARTBEAT_KEY, heartbeat_ms],
                },
            )
            .await;
            if first {
                clipboard::request_force_refresh();
                log(&format!("server: client {id} ready {}x{}", w, h));
            }
        }
        Message::KeepAlive => {
            // Peers reply to our heartbeat; replying again would create a ping-pong loop.
        }
        Message::Clipboard { data, .. } => {
            if !settings.clipboard_sharing_enabled {
                return;
            }
            let minor = peers.get(&id).and_then(|peer| peer.minor).unwrap_or(0);
            let Some(snapshot) =
                il_proto::clipboard::decode(&data, minor == il_proto::FILE_CLIPBOARD_MINOR)
            else {
                return;
            };
            if snapshot.file_offer.is_none() && (snapshot.image.is_some() || snapshot.text.is_some()) {
                cancel_remote(peers, incoming).await;
            }
            if let Some(offer) = snapshot.file_offer {
                if !incoming.contains_key(&offer.id) && settings.file_transfer_enabled {
                    cancel_remote(peers, incoming).await;
                }
                let _ = handle_remote_offer(
                    offer,
                    settings.file_transfer_enabled,
                    Some(id),
                    &settings.transfer_directory(),
                    &mut *writer.lock().await,
                    incoming,
                )
                .await;
                return;
            }
            if let Some(image) = &snapshot.image {
                clipboard::request_write_image(image.clone());
            } else if let Some(text) = &snapshot.text {
                clipboard::request_write_text(text.clone());
            }
        }
        Message::FileClipboard { data } => {
            if !settings.clipboard_sharing_enabled {
                return;
            }
            let Ok(message) = FileClipboardMessage::decode(&data) else {
                return;
            };
            match message {
                FileClipboardMessage::Offer(offer) => {
                    if !incoming.contains_key(&offer.id) && settings.file_transfer_enabled {
                        cancel_remote(peers, incoming).await;
                    }
                    handle_remote_offer(
                        offer,
                        settings.file_transfer_enabled,
                        Some(id),
                        &settings.transfer_directory(),
                        &mut *writer.lock().await,
                        incoming,
                    )
                    .await
                    .ok();
                }
                FileClipboardMessage::Request(request) => {
                    if let Some(cancel) = unsatisfied_request(&request, local_files) {
                        if let Ok(data) = FileClipboardMessage::Cancel(cancel).encode() {
                            send(&writer, &Message::FileClipboard { data }).await;
                        }
                    } else {
                        let host = peers
                            .get(&id)
                            .map(|peer| peer.host.clone())
                            .unwrap_or_default();
                        spawn_send_requested(request, local_files, &host, "TrustedClients.txt");
                    }
                }
                FileClipboardMessage::Cancel(request) => {
                    log(&format!(
                        "server: cancel {} item(s)",
                        request.item_ids.len()
                    ));
                    if incoming.get(&request.offer_id).is_some_and(|e| e.peer == Some(id)) {
                        let _ = remote_cancel(request, incoming);
                    }
                }
            }
        }
        Message::Close | Message::Bad => {
            remove_peer(peers, id);
            if *active == Some(id) {
                *active = None;
                capture::release_remote();
            }
        }
        _ => {}
    }
}

#[allow(clippy::too_many_arguments)]
async fn switch_to_neighbor(
    source_name: &str,
    source_is_local: bool,
    source_size: (i32, i32),
    source_point: (i32, i32),
    edge: ScreenEdge,
    mask: u16,
    layout: &Layout,
    local_bounds: DesktopBounds,
    peers: &mut HashMap<Uuid, Peer>,
    active: &mut Option<Uuid>,
    active_x: &mut i32,
    active_y: &mut i32,
    enter_sequence: &mut u32,
    grab_foreground: bool,
) -> bool {
    let (dx, dy) = edge.delta();
    let Some(neighbor) = layout.neighbor(source_name, dx, dy) else {
        log(&format!("server: switch skipped, no neighbor of {source_name}"));
        return false;
    };
    if neighbor.eq_ignore_ascii_case(&layout.local) {
        if !source_is_local {
            if let Some(previous_writer) = active
                .and_then(|previous| peers.get(&previous))
                .map(|peer| peer.writer.clone())
            {
                send(&previous_writer, &Message::Leave).await;
            }
        }
        *active = None;
        *active_x = 0;
        *active_y = 0;
        let point = mapped_entry(
            edge,
            source_point.0,
            source_point.1,
            source_size,
            (local_bounds.width, local_bounds.height),
        );
        capture::enter(local_bounds.x + point.0, local_bounds.y + point.1);
        if grab_foreground {
            input::grab_foreground_under_cursor();
        }
        log("server: return local");
        return true;
    }
    let Some((target_id, target_writer, target_name, target_size)) = peers
        .iter()
        .find(|(_, peer)| peer.name.eq_ignore_ascii_case(&neighbor))
        .filter(|(_, peer)| peer.initialized)
        .map(|(id, peer)| (*id, peer.writer.clone(), peer.name.clone(), (peer.width, peer.height)))
    else {
        log(&format!("server: switch skipped, peer {neighbor} unavailable"));
        return false;
    };
    let point = mapped_entry(
        edge,
        source_point.0,
        source_point.1,
        source_size,
        target_size,
    );
    if !source_is_local {
        if let Some(previous_writer) = active
            .and_then(|previous| peers.get(&previous))
            .filter(|_| *active != Some(target_id))
            .map(|peer| peer.writer.clone())
        {
            send(&previous_writer, &Message::Leave).await;
        }
    }
    *enter_sequence = enter_sequence.wrapping_add(1);
    send(
        &target_writer,
        &Message::Enter {
            x: point.0.clamp(0, u16::MAX as i32) as u16,
            y: point.1.clamp(0, u16::MAX as i32) as u16,
            seq_num: *enter_sequence,
            mask,
        },
    )
    .await;
    *active = Some(target_id);
    *active_x = point.0;
    *active_y = point.1;
    if source_is_local {
        let center = capture::primary_center();
        capture::leave(center.0, center.1);
    }
    log(&format!("server: enter {target_name}"));
    true
}

#[allow(clippy::too_many_arguments)]
async fn execute_hotkey_action(
    action: &str,
    layout: &Layout,
    local_bounds: DesktopBounds,
    settings: &Settings,
    peers: &mut HashMap<Uuid, Peer>,
    active: &mut Option<Uuid>,
    active_x: &mut i32,
    active_y: &mut i32,
    enter_sequence: &mut u32,
    locked: &mut bool,
) -> bool {
    let (name, argument) = match action.split_once(':') {
        Some((name, argument)) => (name.trim(), argument.trim()),
        None => (action.trim(), ""),
    };
    match name {
        "switchToScreen" => {
            switch_to_screen(
                argument,
                layout,
                local_bounds,
                settings,
                peers,
                active,
                active_x,
                active_y,
                enter_sequence,
                !settings.dont_take_foreground_window,
            )
            .await
        }
        "switchInDirection" => {
            let (dx, dy) = match argument.to_ascii_lowercase().as_str() {
                "left" => (-1, 0),
                "right" => (1, 0),
                "up" => (0, -1),
                "down" => (0, 1),
                other => {
                    log(&format!("server: unknown direction {other}"));
                    return false;
                }
            };
            switch_screen(
                layout, local_bounds, settings, peers, active, active_x, active_y,
                enter_sequence, dx, dy,
            )
            .await;
            true
        }
        "lockCursorToScreen" => {
            match argument {
                "on" => *locked = true,
                "off" => *locked = false,
                _ => *locked = !*locked,
            }
            log(&format!(
                "server: cursor lock {}",
                if *locked { "on" } else { "off" }
            ));
            true
        }
        other => {
            log(&format!("server: unsupported hotkey action {other}"));
            false
        }
    }
}

#[allow(clippy::too_many_arguments)]
async fn switch_to_screen(
    target_name: &str,
    layout: &Layout,
    local_bounds: DesktopBounds,
    settings: &Settings,
    peers: &mut HashMap<Uuid, Peer>,
    active: &mut Option<Uuid>,
    active_x: &mut i32,
    active_y: &mut i32,
    enter_sequence: &mut u32,
    grab_foreground: bool,
) -> bool {
    if target_name.is_empty() {
        return false;
    }
    if target_name.eq_ignore_ascii_case(&layout.local) {
        if let Some(previous_writer) = active
            .and_then(|previous| peers.get(&previous))
            .map(|peer| peer.writer.clone())
        {
            send(&previous_writer, &Message::Leave).await;
        }
        *active = None;
        *active_x = 0;
        *active_y = 0;
        let center = capture::primary_center();
        capture::enter(center.0, center.1);
        if grab_foreground {
            input::grab_foreground_under_cursor();
        }
        log("server: hotkey return local");
        return true;
    }
    let Some((target_id, target_writer, target_name_out, target_size)) = peers
        .iter()
        .find(|(_, peer)| peer.name.eq_ignore_ascii_case(target_name))
        .filter(|(_, peer)| peer.initialized)
        .map(|(id, peer)| (*id, peer.writer.clone(), peer.name.clone(), (peer.width, peer.height)))
    else {
        log(&format!("server: hotkey target {target_name} unavailable"));
        return false;
    };
    if *active != Some(target_id) {
        if let Some(previous_writer) = active
            .and_then(|previous| peers.get(&previous))
            .map(|peer| peer.writer.clone())
        {
            send(&previous_writer, &Message::Leave).await;
        }
        let center_x = (target_size.0 / 2) as u16;
        let center_y = (target_size.1 / 2) as u16;
        *enter_sequence = enter_sequence.wrapping_add(1);
        send(
            &target_writer,
            &Message::Enter {
                x: center_x,
                y: center_y,
                seq_num: *enter_sequence,
                mask: 0,
            },
        )
        .await;
        *active = Some(target_id);
        *active_x = center_x as i32;
        *active_y = center_y as i32;
        let center = capture::primary_center();
        capture::leave(center.0, center.1);
        log(&format!("server: hotkey enter {target_name_out}"));
    }
    let _ = local_bounds;
    let _ = settings;
    true
}

#[allow(clippy::too_many_arguments)]
async fn switch_screen(
    layout: &Layout,
    local_bounds: DesktopBounds,
    settings: &Settings,
    peers: &mut HashMap<Uuid, Peer>,
    active: &mut Option<Uuid>,
    active_x: &mut i32,
    active_y: &mut i32,
    enter_sequence: &mut u32,
    dx: i32,
    dy: i32,
) {
    let edge = match (dx, dy) {
        (-1, _) => ScreenEdge::Left,
        (1, _) => ScreenEdge::Right,
        (_, -1) => ScreenEdge::Up,
        _ => ScreenEdge::Down,
    };
    let local_size = (local_bounds.width.max(1), local_bounds.height.max(1));
    let local_point = (local_size.0 / 2, local_size.1 / 2);
    let (source_name, is_local, size, point) = match *active {
        Some(id) => match peers.get(&id) {
            Some(peer) => (
                peer.name.clone(),
                false,
                (peer.width.max(1), peer.height.max(1)),
                (peer.width / 2, peer.height / 2),
            ),
            None => (layout.local.clone(), true, local_size, local_point),
        },
        None => (layout.local.clone(), true, local_size, local_point),
    };
    switch_to_neighbor(
        &source_name,
        is_local,
        size,
        point,
        edge,
        0,
        layout,
        local_bounds,
        peers,
        active,
        active_x,
        active_y,
        enter_sequence,
        !settings.dont_take_foreground_window,
    )
    .await;
}

async fn send_pointer_move(
    writer: &PeerWriter,
    settings: &Settings,
    x: i32,
    y: i32,
    dx: i32,
    dy: i32,
    size: (i32, i32),
) {
    if settings.use_relative_mouse_moves {
        send(
            writer,
            &Message::MouseRelative {
                dx: dx.clamp(i16::MIN as i32, i16::MAX as i32) as i16,
                dy: dy.clamp(i16::MIN as i32, i16::MAX as i32) as i16,
            },
        )
        .await;
    } else {
        send(
            writer,
            &Message::MouseMove {
                x: x.clamp(0, (size.0 - 1).max(0)) as u16,
                y: y.clamp(0, (size.1 - 1).max(0)) as u16,
            },
        )
        .await;
    }
}

#[allow(clippy::too_many_arguments)]
async fn handle_capture(
    layout: &Layout,
    local_bounds: DesktopBounds,
    corners: DeadCorners,
    settings: &Settings,
    switch: &mut SwitchControl,
    locked: bool,
    peers: &mut HashMap<Uuid, Peer>,
    active: &mut Option<Uuid>,
    active_x: &mut i32,
    active_y: &mut i32,
    enter_sequence: &mut u32,
    event: CapturedEvent,
) {
    let grab_foreground = !settings.dont_take_foreground_window;
    match event {
        CapturedEvent::MouseMove { x, y, mask } => {
            if active.is_some() || locked {
                return;
            }
            let bounds = local_bounds;
            let point = (x - bounds.x, y - bounds.y);
            switch.track(point);
            let Some((_, _, edge)) = edge_direction(x, y, bounds, false, &corners) else {
                if switch.wait.is_some() {
                    log("server: switch wait cancelled");
                }
                switch.note_inside(point, (bounds.width.max(1), bounds.height.max(1)));
                switch.stop_wait();
                return;
            };
            let source_size = (bounds.width.max(1), bounds.height.max(1));
            if !switch.allow(edge, None, &layout.local, source_size, point, mask) {
                return;
            }
            switch_to_neighbor(
                &layout.local,
                true,
                source_size,
                point,
                edge,
                mask,
                layout,
                local_bounds,
                peers,
                active,
                active_x,
                active_y,
                enter_sequence,
                grab_foreground,
            )
            .await;
        }
        CapturedEvent::MouseRelative { dx, dy, mask } => {
            let Some(id) = *active else { return };
            let Some((peer_writer, peer_name, peer_width, peer_height)) = peers
                .get(&id)
                .map(|peer| (peer.writer.clone(), peer.name.clone(), peer.width, peer.height))
            else {
                *active = None;
                let center = capture::primary_center();
                capture::enter(center.0, center.1);
                return;
            };
            switch.note_delta(dx, dy);
            *active_x += dx;
            *active_y += dy;
            let source_size = (peer_width.max(1), peer_height.max(1));
            let bounds = DesktopBounds {
                x: 0,
                y: 0,
                width: source_size.0,
                height: source_size.1,
            };
            let edge = if locked {
                None
            } else {
                edge_direction(*active_x, *active_y, bounds, true, &corners)
            };
            let Some((_, _, edge)) = edge else {
                switch.note_inside((*active_x, *active_y), source_size);
                switch.stop_wait();
                send_pointer_move(
                    &peer_writer,
                    settings,
                    *active_x,
                    *active_y,
                    dx,
                    dy,
                    source_size,
                )
                .await;
                return;
            };
            let point = (*active_x, *active_y);
            if !switch.allow(edge, Some(id), &peer_name, source_size, point, mask) {
                *active_x = (*active_x).clamp(0, peer_width - 1);
                *active_y = (*active_y).clamp(0, peer_height - 1);
                send(
                    &peer_writer,
                    &Message::MouseMove {
                        x: (*active_x).max(0) as u16,
                        y: (*active_y).max(0) as u16,
                    },
                )
                .await;
                return;
            }
            switch.stop_wait();
            switch_to_neighbor(
                &peer_name,
                false,
                source_size,
                point,
                edge,
                mask,
                layout,
                local_bounds,
                peers,
                active,
                active_x,
                active_y,
                enter_sequence,
                grab_foreground,
            )
            .await;
        }
        CapturedEvent::MouseButton { button, down } => {
            if let Some(peer) = active.and_then(|id| peers.get(&id)) {
                let message = if down {
                    Message::MouseDown { button }
                } else {
                    Message::MouseUp { button }
                };
                send(&peer.writer.clone(), &message).await;
            }
        }
        CapturedEvent::Wheel { x, y } => {
            if let Some(peer) = active.and_then(|id| peers.get(&id)) {
                send(
                    &peer.writer.clone(),
                    &Message::MouseWheel {
                        x_delta: x,
                        y_delta: y,
                    },
                )
                .await;
            }
        }
        CapturedEvent::Key {
            key,
            mask,
            down,
            repeat,
        } => {
            if let Some(peer) = active.and_then(|id| peers.get(&id)) {
                if let Some(key) = key {
                    let message = if repeat {
                        Message::KeyRepeat {
                            key,
                            mask,
                            count: 1,
                            button: 0,
                        }
                    } else if down {
                        Message::KeyDown {
                            key,
                            mask,
                            button: 0,
                        }
                    } else {
                        Message::KeyUp {
                            key,
                            mask,
                            button: 0,
                        }
                    };
                    send(&peer.writer.clone(), &message).await;
                }
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn layout() -> Layout {
        Layout::from_settings(&Settings {
            local_screen_name: "pc".into(),
            server_screen_grid: Some(vec![
                vec![None, None, None, None, None],
                vec![
                    None,
                    Some("left".into()),
                    Some("pc".into()),
                    Some("right".into()),
                    None,
                ],
                vec![None, None, None, None, None],
            ]),
            ..Default::default()
        })
    }

    #[test]
    fn grid_neighbors_are_directional() {
        let layout = layout();
        assert_eq!(layout.neighbor("PC", -1, 0).as_deref(), Some("left"));
        assert_eq!(layout.neighbor("pc", 1, 0).as_deref(), Some("right"));
    }

    fn switch_settings(wait: bool, wait_ms: u32, two: bool, two_ms: u32) -> Settings {
        Settings {
            switch_after_waiting: wait,
            switch_after_waiting_ms: wait_ms,
            switch_on_double_tap: two,
            switch_on_double_tap_ms: two_ms,
            ..Default::default()
        }
    }

    #[test]
    fn switch_wait_delays_the_transition() {
        let mut control = SwitchControl::from_settings(&switch_settings(true, 250, false, 0));
        assert!(!control.allow(ScreenEdge::Right, None, "pc", (100, 100), (99, 50), 0));
        let request = control.wait.as_ref().expect("wait request recorded");
        assert_eq!(request.edge, ScreenEdge::Right);
        assert!(request.source_is_local);
        // repeated hits in the same direction keep the pending request
        assert!(!control.allow(ScreenEdge::Right, None, "pc", (100, 100), (99, 50), 0));
        assert!(control.wait.is_some());
    }

    #[test]
    fn switch_two_tap_requires_a_bounce() {
        let mut control = SwitchControl::from_settings(&switch_settings(false, 0, true, 250));
        assert!(!control.allow(ScreenEdge::Right, None, "pc", (100, 100), (99, 50), 0));
        control.note_delta(-10, 0);
        control.note_delta(-10, 0);
        control.note_inside((50, 50), (100, 100));
        assert!(control.armed, "moving inward arms the second tap");
        assert!(control.allow(ScreenEdge::Right, None, "pc", (100, 100), (99, 50), 0));
    }

    #[test]
    fn switch_without_options_is_immediate() {
        let mut control = SwitchControl::from_settings(&switch_settings(false, 0, false, 0));
        assert!(control.allow(ScreenEdge::Left, None, "pc", (100, 100), (0, 50), 0));
    }

    #[test]
    fn edge_mapping_keeps_proportional_position() {
        let (x, y) = mapped_entry(ScreenEdge::Right, 100, 0, (200, 100), (400, 200));
        assert_eq!((x, y), (0, 0));
    }

    #[test]
    fn outside_only_rejects_inside_points() {
        let bounds = DesktopBounds {
            x: 0,
            y: 0,
            width: 100,
            height: 100,
        };
        let open = DeadCorners {
            top_left: false,
            top_right: false,
            bottom_left: false,
            bottom_right: false,
            size: 0,
        };
        assert!(edge_direction(50, 50, bounds, true, &open).is_none());
        assert!(edge_direction(100, 50, bounds, true, &open).is_some());
        let blocked = DeadCorners {
            top_right: true,
            size: 20,
            ..open
        };
        assert!(edge_direction(100, 5, bounds, true, &blocked).is_none());
        assert!(edge_direction(100, 50, bounds, true, &blocked).is_some());
    }
}
