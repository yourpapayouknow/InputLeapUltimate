import Foundation
import Network
import InputLeapProtocol
import InputLeapPlatform

public enum SessionState: Sendable {
    case disconnected
    case connecting
    case handshaking
    case ready
    case failed(String)
}

public struct ClientOptions: Equatable, Sendable {
    public static let heartbeat: UInt32 = 0x4841_5254 // HART
    public static let clipboardSharing: UInt32 = 0x434C_5053 // CLPS
    public static let clipboardSharingSize: UInt32 = 0x434C_535A // CLSZ

    private var values: [UInt32: Int32] = [:]

    public init() {}

    public init?(wireValues: [UInt32]) {
        guard wireValues.count.isMultiple(of: 2) else { return nil }
        for index in stride(from: 0, to: wireValues.count, by: 2) {
            values[wireValues[index]] = Int32(bitPattern: wireValues[index + 1])
        }
    }

    public subscript(id: UInt32) -> Int32? { values[id] }

    public var clipboardSharingEnabled: Bool {
        (self[Self.clipboardSharing].map { $0 != 0 } ?? true) && self[Self.clipboardSharingSize] != 0
    }

    public var maximumClipboardSize: Int? {
        self[Self.clipboardSharingSize].map { max(0, Int($0)) }
    }

    public var heartbeatRate: TimeInterval? {
        guard let milliseconds = self[Self.heartbeat], milliseconds > 0 else { return nil }
        return TimeInterval(milliseconds) / 1_000
    }
}

final class KeepAliveMonitor: @unchecked Sendable {
    private let queue: DispatchQueue
    private let onTimeout: @Sendable () -> Void
    private var timer: DispatchSourceTimer?

    init(queue: DispatchQueue, onTimeout: @escaping @Sendable () -> Void) {
        self.queue = queue
        self.onTimeout = onTimeout
    }

    func reset(after interval: TimeInterval) {
        cancel()
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now() + interval)
        timer.setEventHandler(handler: onTimeout)
        self.timer = timer
        timer.resume()
    }

    func cancel() {
        timer?.cancel()
        timer = nil
    }
}

public final class ClientSession: @unchecked Sendable {
    private var connection: NWConnection?
    private let queue = DispatchQueue(label: "inputleap.client.queue")
    private let filter = PacketStreamFilter()
    private let injector = MacOSInputInjector()
    private let clientName: String
    private let reconnectDelay: TimeInterval
    private let accessibilityCheckInterval: TimeInterval
    private let accessibilityTrusted: @Sendable () -> Bool
    private let tlsConfiguration: ControlTLSConfiguration?
    private var endpoint: (host: String, port: UInt16)?
    private var reconnectWorkItem: DispatchWorkItem?
    private var keepAliveTimeout: TimeInterval?
    private var accessibilityTimer: DispatchSourceTimer?
    private var shouldReconnect = false
    private var negotiatedProtocolMinor: UInt16?
    private var clipboardSequence: UInt32 = 0
    private lazy var keepAliveMonitor = KeepAliveMonitor(queue: queue) { [weak self] in
        self?.handleKeepAliveTimeout()
    }

    public private(set) var state: SessionState = .disconnected
    public private(set) var options = ClientOptions()
    public var usesTLS: Bool { tlsConfiguration != nil }
    public var onStateChanged: ((SessionState) -> Void)?
    public var onClipboardSnapshot: ((ClipboardSnapshot) -> Void)?
    public var onFileClipboardMessage: ((FileClipboardMessage) -> Void)?

    public init(
        clientName: String = "mac",
        reconnectDelay: TimeInterval = 1.0,
        accessibilityCheckInterval: TimeInterval = 1.0,
        accessibilityTrusted: @escaping @Sendable () -> Bool = PlatformUtils.checkAccessibilityPermissions,
        tlsConfiguration: ControlTLSConfiguration? = nil
    ) {
        self.clientName = clientName
        self.reconnectDelay = reconnectDelay
        self.accessibilityCheckInterval = accessibilityCheckInterval
        self.accessibilityTrusted = accessibilityTrusted
        self.tlsConfiguration = tlsConfiguration
    }

    public func connect(host: String, port: UInt16 = 24800) {
        endpoint = (host, port)
        shouldReconnect = true
        reconnectWorkItem?.cancel()
        reconnectWorkItem = nil
        startConnection()
    }

    private func startConnection() {
        guard let endpoint else { return }
        connection?.cancel()
        filter.reset()
        keepAliveMonitor.cancel()
        negotiatedProtocolMinor = nil
        clipboardSequence = 0

        let endpointHost = NWEndpoint.Host(endpoint.host)
        let endpointPort = NWEndpoint.Port(rawValue: endpoint.port) ?? 24800
        let parameters: NWParameters
        do {
            parameters = try makeControlParameters(tlsConfiguration)
        } catch {
            updateState(.failed(error.localizedDescription))
            return
        }
        let conn = NWConnection(host: endpointHost, port: endpointPort, using: parameters)
        self.connection = conn

        updateState(.connecting)

        conn.stateUpdateHandler = { [weak self] connState in
            guard let self = self else { return }
            guard self.connection === conn else { return }
            switch connState {
            case .ready:
                self.updateState(.handshaking)
                self.receiveLoop(conn)
            case .failed:
                self.handleConnectionLoss(conn)
            case .cancelled:
                self.handleConnectionLoss(conn)
            default:
                break
            }
        }

        conn.start(queue: queue)
    }

    public func disconnect() {
        shouldReconnect = false
        reconnectWorkItem?.cancel()
        reconnectWorkItem = nil
        keepAliveMonitor.cancel()
        accessibilityTimer?.cancel()
        accessibilityTimer = nil
        let conn = connection
        connection = nil
        conn?.cancel()
        filter.reset()
        negotiatedProtocolMinor = nil
        clipboardSequence = 0
        updateState(.disconnected)
    }

    public func clipboardProtocolMinor() -> UInt16? {
        queue.sync { negotiatedProtocolMinor }
    }

    public func supportsFileClipboard() -> Bool {
        queue.sync {
            negotiatedProtocolMinor.map {
                $0 >= minimumFileClipboardProtocolMinorVersion
            } ?? false
        }
    }

    public func supportsAtomicFileClipboard() -> Bool {
        queue.sync {
            negotiatedProtocolMinor.map {
                $0 >= atomicFileClipboardProtocolMinorVersion
            } ?? false
        }
    }

    public func sendClipboardSnapshot(_ snapshot: ClipboardSnapshot) throws {
        let atomicData = try ClipboardPayload.encode(snapshot)
        let originalTextData = snapshot.text.map {
            ClipboardPayload.encodeText($0)
        }
        let legacyTextData = snapshot.text.map {
            ClipboardPayload.encodeText($0, useLegacyNativeFormat: true)
        }
        queue.async { [weak self] in
            guard let self, let protocolMinor = self.negotiatedProtocolMinor else {
                return
            }
            let data: Data?
            if protocolMinor >= atomicFileClipboardProtocolMinorVersion {
                data = atomicData
            } else if protocolMinor == legacyNativeClipboardProtocolMinorVersion {
                data = legacyTextData
            } else {
                data = originalTextData
            }
            guard let data else { return }
            self.send(message: .clipboard(
                id: 0,
                seqNum: self.clipboardSequence,
                mark: 0,
                data: data
            ))
        }
    }

    public func sendFileClipboard(_ message: FileClipboardMessage) throws {
        let data = try message.encode()
        queue.async { [weak self] in
            guard let self,
                  self.negotiatedProtocolMinor.map({
                      $0 >= minimumFileClipboardProtocolMinorVersion
                  }) == true else {
                return
            }
            self.send(message: .fileClipboard(data: data))
        }
    }

    private func updateState(_ newState: SessionState) {
        self.state = newState
        onStateChanged?(newState)
    }

    private func send(message: Message) {
        guard let conn = connection else { return }
        let data = message.encodeFramed()
        conn.send(content: data, completion: .contentProcessed({ error in
            if let error = error {
                print("Client send error: \(error)")
            }
        }))
    }

    private func receiveLoop(_ conn: NWConnection) {
        guard connection === conn else { return }
        conn.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, context, isComplete, error in
            guard let self = self else { return }
            guard self.connection === conn else { return }

            if let data = data, !data.isEmpty {
                self.resetKeepAliveDeadline()
                self.filter.append(data)
                guard self.processPackets(from: conn) else { return }
            }

            if isComplete || error != nil {
                self.handleConnectionLoss(conn)
            } else {
                self.receiveLoop(conn)
            }
        }
    }

    private func resetKeepAliveDeadline() {
        guard let keepAliveTimeout else { return }
        keepAliveMonitor.reset(after: keepAliveTimeout)
    }

    private func handleKeepAliveTimeout() {
        guard let conn = connection else { return }
        handleConnectionLoss(conn)
    }

    private func handleConnectionLoss(_ conn: NWConnection) {
        guard connection === conn else { return }
        keepAliveMonitor.cancel()
        connection = nil
        conn.cancel()
        filter.reset()
        negotiatedProtocolMinor = nil

        guard shouldReconnect else {
            updateState(.disconnected)
            return
        }

        updateState(.connecting)
        let workItem = DispatchWorkItem { [weak self] in
            guard let self, self.shouldReconnect, self.connection == nil else { return }
            self.reconnectWorkItem = nil
            self.startConnection()
        }
        reconnectWorkItem?.cancel()
        reconnectWorkItem = workItem
        queue.asyncAfter(deadline: .now() + reconnectDelay, execute: workItem)
    }

    private func startAccessibilityMonitor() {
        accessibilityTimer?.cancel()
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now() + accessibilityCheckInterval, repeating: accessibilityCheckInterval)
        timer.setEventHandler { [weak self] in
            guard let self, !self.accessibilityTrusted() else { return }
            self.failSession("Accessibility permission was revoked.")
        }
        accessibilityTimer = timer
        timer.resume()
    }

    private func failSession(_ message: String) {
        shouldReconnect = false
        reconnectWorkItem?.cancel()
        reconnectWorkItem = nil
        keepAliveMonitor.cancel()
        accessibilityTimer?.cancel()
        accessibilityTimer = nil
        let conn = connection
        connection = nil
        conn?.cancel()
        filter.reset()
        negotiatedProtocolMinor = nil
        updateState(.failed(message))
    }

    private func processPackets(from conn: NWConnection) -> Bool {
        while true {
            do {
                guard let payload = try filter.popNextPacket() else { break }
                let message = try Message.decode(payload: payload)
                handleMessage(message)
            } catch {
                print("Protocol parse error: \(error)")
                handleConnectionLoss(conn)
                return false
            }
        }
        return true
    }

    private func handleMessage(_ msg: Message) {
        switch msg {
        case .hello(let major, let minor):
            let negotiatedMinor = min(minor, inputLeapProtocolMinorVersion)
            negotiatedProtocolMinor = major == inputLeapProtocolMajorVersion
                ? negotiatedMinor
                : nil
            send(message: .helloBack(
                major: inputLeapProtocolMajorVersion,
                minor: negotiatedMinor,
                clientName: clientName
            ))
        case .queryInfo:
            let bounds = MacOSInputCapture.desktopBounds()
            send(message: .info(
                x: UInt16(clamping: bounds.x),
                y: UInt16(clamping: bounds.y),
                w: UInt16(clamping: bounds.width),
                h: UInt16(clamping: bounds.height),
                warp: 0,
                mx: UInt16(clamping: bounds.width / 2),
                my: UInt16(clamping: bounds.height / 2)
            ))
        case .infoAck:
            break
        case .resetOptions:
            options = ClientOptions()
            keepAliveTimeout = nil
            keepAliveMonitor.cancel()
        case .setOptions(let wireValues):
            guard let parsed = ClientOptions(wireValues: wireValues) else {
                failSession("Invalid DSOP option list")
                return
            }
            options = parsed
            keepAliveTimeout = parsed.heartbeatRate.map { $0 * 3 }
            resetKeepAliveDeadline()
            updateState(.ready)
            startAccessibilityMonitor()
        case .keepAlive:
            send(message: .keepAlive)
            send(message: .noOp)
        case .keyDown(let key, let mask, _):
            injector.postKeyDown(keyID: key, mask: mask)
        case .keyRepeat(let key, let mask, _, _):
            injector.postKeyDown(keyID: key, mask: mask)
        case .keyUp(let key, let mask, _):
            injector.postKeyUp(keyID: key, mask: mask)
        case .enter(let x, let y, let seqNum, let mask):
            clipboardSequence = seqNum
            injector.setModifierMask(mask)
            injector.postMouseMove(x: x, y: y)
        case .leave:
            injector.releaseAllModifiers()
        case .mouseMove(let x, let y):
            injector.postMouseMove(x: x, y: y)
        case .mouseRelative(let dx, let dy):
            injector.postMouseRelative(dx: dx, dy: dy)
        case .mouseDown(let button):
            injector.postMouseDown(button: button)
        case .mouseUp(let button):
            injector.postMouseUp(button: button)
        case .mouseWheel(let xDelta, let yDelta):
            injector.postMouseWheel(xDelta: xDelta, yDelta: yDelta)
        case .clipboard(_, _, _, let data):
            guard options.clipboardSharingEnabled,
                  options.maximumClipboardSize.map({ data.count <= $0 }) ?? true else { return }
            guard var snapshot = ClipboardPayload.decode(
                data,
                allowLegacyNativeFormat:
                    negotiatedProtocolMinor == legacyNativeClipboardProtocolMinorVersion
            ) else {
                return
            }
            if negotiatedProtocolMinor.map({
                $0 >= atomicFileClipboardProtocolMinorVersion
            }) != true {
                snapshot = ClipboardSnapshot(text: snapshot.text)
            }
            onClipboardSnapshot?(snapshot)
        case .fileClipboard(let data):
            guard negotiatedProtocolMinor.map({
                $0 >= minimumFileClipboardProtocolMinorVersion
            }) == true,
                  let message = try? FileClipboardMessage.decode(data) else {
                return
            }
            onFileClipboardMessage?(message)
        default:
            break
        }
    }
}
