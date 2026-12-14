import Foundation
import Network
import InputLeapProtocol
import InputLeapPlatform

public struct ServerClipboardPeer: Hashable, Sendable {
    fileprivate let connectionID: UUID
    public let host: String
    public let protocolMinor: UInt16

    public var supportsFileClipboard: Bool {
        protocolMinor >= minimumFileClipboardProtocolMinorVersion
    }

    public var supportsAtomicClipboard: Bool {
        protocolMinor >= atomicFileClipboardProtocolMinorVersion
    }
}

public final class ServerSession: @unchecked Sendable {
    private final class ClientConnection: @unchecked Sendable {
        let connection: NWConnection
        let filter = PacketStreamFilter()
        var name: String?
        var width: Int32 = 1_920
        var height: Int32 = 1_080
        var protocolMinor: UInt16?
        var lastActivity = Date()

        init(_ connection: NWConnection) {
            self.connection = connection
        }
    }

    private var listener: NWListener?
    private var heartbeatTimer: DispatchSourceTimer?
    private var connections: [UUID: ClientConnection] = [:]
    private let queue = DispatchQueue(label: "inputleap.server.queue")
    private let tlsConfiguration: ControlTLSConfiguration?
    private let screenLayout: ServerScreenLayout?
    private let inputCapture: MacOSInputCapture?
    private var activeScreenName: String?
    private var activeX: Int32 = 0
    private var activeY: Int32 = 0
    private var enterSequence: UInt32 = 0
    private var lastModifierMask: UInt16 = 0
    private var lastLocalBounds: MacOSDisplayBounds?
    private let heartbeatRate: TimeInterval

    public private(set) var state: SessionState = .disconnected
    public var usesTLS: Bool { tlsConfiguration != nil }
    public var onStateChanged: ((SessionState) -> Void)?
    public var onClipboardSnapshot: ((ClipboardSnapshot, ServerClipboardPeer) -> Void)?
    public var onFileClipboardMessage: ((FileClipboardMessage, ServerClipboardPeer) -> Void)?
    public var onClipboardPeerDisconnected: ((ServerClipboardPeer) -> Void)?

    public init(
        tlsConfiguration: ControlTLSConfiguration? = nil,
        screenLayout: ServerScreenLayout? = nil,
        inputCapture: MacOSInputCapture? = nil,
        heartbeatRate: TimeInterval = 1
    ) {
        // Configure the server and its stale-client detection interval.
        self.tlsConfiguration = tlsConfiguration
        self.screenLayout = screenLayout
        self.inputCapture = inputCapture
        self.heartbeatRate = heartbeatRate
        self.activeScreenName = screenLayout?.localScreenName
    }

    public func start(port: UInt16 = 24800) throws {
        // Start input capture, the control listener, and client heartbeat monitoring.
        if let inputCapture {
            try inputCapture.start { [weak self] event, delivery in
                guard let self else { return false }
                if delivery == .asynchronous {
                    self.queue.async { [weak self] in
                        _ = self?.processCapturedInput(event)
                    }
                    return false
                }
                return self.routeCapturedInput(event)
            }
        }

        let endpointPort = NWEndpoint.Port(rawValue: port) ?? 24800
        let listener: NWListener
        do {
            listener = try NWListener(using: makeControlParameters(tlsConfiguration), on: endpointPort)
        } catch {
            inputCapture?.stop()
            throw error
        }
        self.listener = listener

        listener.newConnectionHandler = { [weak self] conn in
            self?.handleNewConnection(conn)
        }

        listener.stateUpdateHandler = { [weak self] state in
            switch state {
            case .ready:
                self?.updateState(.connecting)
            case .failed(let err):
                self?.inputCapture?.stop()
                self?.updateState(.failed(err.localizedDescription))
            case .cancelled:
                self?.updateState(.disconnected)
            default:
                break
            }
        }

        listener.start(queue: queue)
        startHeartbeatMonitoring()
    }

    public func stop() {
        // Stop heartbeat monitoring and release all control connections.
        let activeConnections = connections.values
        connections.removeAll()
        heartbeatTimer?.cancel()
        heartbeatTimer = nil
        listener?.cancel()
        listener = nil
        activeConnections.forEach { $0.connection.cancel() }
        inputCapture?.stop()
        activeScreenName = screenLayout?.localScreenName
        updateState(.disconnected)
    }

    private func updateState(_ newState: SessionState) {
        self.state = newState
        onStateChanged?(newState)
    }

    private func handleNewConnection(_ conn: NWConnection) {
        do {
            try tlsConfiguration?.identity.unlockForTLS()
        } catch {
            conn.cancel()
            updateState(.failed(error.localizedDescription))
            return
        }
        let id = UUID()
        let client = ClientConnection(conn)
        connections[id] = client
        conn.stateUpdateHandler = { [weak self] state in
            guard let self, self.connections[id] != nil else { return }
            switch state {
            case .ready:
                self.startHandshake(client)
                self.receiveLoop(client, id: id)
            case .failed, .cancelled:
                self.removeConnection(id)
            default:
                break
            }
        }
        conn.start(queue: queue)
    }

    private func startHandshake(_ client: ClientConnection) {
        send(
            message: .hello(
                major: inputLeapProtocolMajorVersion,
                minor: inputLeapProtocolMinorVersion
            ),
            to: client
        )
        updateState(.handshaking)
    }

    public func send(message: Message) {
        connections.values.forEach { send(message: message, to: $0) }
    }

    public func fileTransferPeerHost() -> String? {
        queue.sync {
            let activeClient = activeScreenName.flatMap { client(named: $0) }
            guard let client = activeClient ?? (connections.count == 1 ? connections.values.first : nil),
                  case .hostPort(let host, _) = client.connection.endpoint else { return nil }
            return String(describing: host)
        }
    }

    public func clipboardPeer() -> ServerClipboardPeer? {
        queue.sync {
            let activeClient = activeScreenName.flatMap { client(named: $0) }
            /* 连接表可能残留半开连接：退化到"最近活动且已握手"的客户端，而不是直接放弃。 */
            let fallback = activeClient ?? connections
                .filter { $0.value.protocolMinor != nil }
                .max(by: { $0.value.lastActivity < $1.value.lastActivity })?
                .value
            guard let client = fallback,
                  let protocolMinor = client.protocolMinor,
                  let id = connections.first(where: { $0.value === client })?.key,
                  case .hostPort(let host, _) = client.connection.endpoint else { return nil }
            return ServerClipboardPeer(
                connectionID: id,
                host: String(describing: host),
                protocolMinor: protocolMinor
            )
        }
    }

    public func sendClipboardSnapshot(
        _ snapshot: ClipboardSnapshot,
        to peer: ServerClipboardPeer
    ) throws {
        let data: Data?
        if peer.protocolMinor >= atomicFileClipboardProtocolMinorVersion {
            data = try ClipboardPayload.encode(snapshot)
        } else if peer.protocolMinor == legacyNativeClipboardProtocolMinorVersion {
            data = snapshot.text.map {
                ClipboardPayload.encodeText($0, useLegacyNativeFormat: true)
            }
        } else {
            data = snapshot.text.map {
                ClipboardPayload.encodeText($0)
            }
        }
        guard let data else { return }
        queue.async { [weak self] in
            guard let self,
                  let client = self.connections[peer.connectionID],
                  client.protocolMinor == peer.protocolMinor else {
                return
            }
            self.send(message: .clipboard(
                id: 0,
                seqNum: self.enterSequence,
                mark: 0,
                data: data
            ), to: client)
        }
    }

    public func sendFileClipboard(
        _ message: FileClipboardMessage,
        to peer: ServerClipboardPeer
    ) throws {
        let data = try message.encode()
        queue.async { [weak self] in
            guard let self,
                  let client = self.connections[peer.connectionID],
                  client.protocolMinor.map({
                      $0 >= minimumFileClipboardProtocolMinorVersion
                  }) == true else {
                return
            }
            self.send(message: .fileClipboard(data: data), to: client)
        }
    }

    func routeCapturedInput(_ event: MacOSCapturedInputEvent) -> Bool {
        queue.sync { processCapturedInput(event) }
    }

    private func send(message: Message, to client: ClientConnection) {
        let data = message.encodeFramed()
        client.connection.send(content: data, completion: .contentProcessed({ _ in }))
    }

    private func startHeartbeatMonitoring() {
        // Send protocol heartbeats and remove clients that no longer answer.
        heartbeatTimer?.cancel()
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now() + heartbeatRate, repeating: heartbeatRate)
        timer.setEventHandler { [weak self] in self?.heartbeatClients() }
        timer.resume()
        heartbeatTimer = timer
    }

    private func heartbeatClients() {
        // Keep live peers active while expiring half-open TCP connections.
        let now = Date()
        for (id, client) in connections {
            if now.timeIntervalSince(client.lastActivity) >= heartbeatRate * 3 {
                removeConnection(id)
            } else if client.protocolMinor != nil {
                send(message: .keepAlive, to: client)
            }
        }
    }

    private func receiveLoop(_ client: ClientConnection, id: UUID) {
        client.connection.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, _, isComplete, error in
            guard let self = self else { return }
            guard self.connections[id] === client else { return }

            if let data = data, !data.isEmpty {
                client.lastActivity = Date()
                client.filter.append(data)
                guard self.processPackets(client, id: id) else { return }
            }

            if isComplete || error != nil {
                self.removeConnection(id)
            } else {
                self.receiveLoop(client, id: id)
            }
        }
    }

    private func processPackets(_ client: ClientConnection, id: UUID) -> Bool {
        while true {
            do {
                guard let payload = try client.filter.popNextPacket() else { break }
                let message = try Message.decode(payload: payload)
                handleMessage(message, from: client, id: id)
            } catch {
                print("Server parse error: \(error)")
                removeConnection(id)
                return false
            }
        }
        return true
    }

    private func handleMessage(_ msg: Message, from client: ClientConnection, id: UUID) {
        switch msg {
        case .helloBack(let major, let minor, let clientName):
            client.name = clientName
            client.protocolMinor = major == inputLeapProtocolMajorVersion
                ? min(minor, inputLeapProtocolMinorVersion)
                : nil
            send(message: .queryInfo, to: client)
        case .info(_, _, let width, let height, _, _, _):
            client.width = max(1, Int32(width))
            client.height = max(1, Int32(height))
            send(message: .infoAck, to: client)
            send(message: .setOptions(options: [
                ClientOptions.heartbeat,
                UInt32(max(1, min(Int(heartbeatRate * 1_000), Int(UInt32.max)))),
            ]), to: client)
            updateState(.ready)
            if let name = client.name {
                /* 同名新客户端接管（例如登录界面控制端交给登录后的用户 Agent）：
                 * 保留活动屏幕与坐标，直接替换旧连接并补发当前位置，不把光标打回本机。 */
                let stale = connections.filter {
                    $0.key != id && $0.value.name?.caseInsensitiveCompare(name) == .orderedSame
                }
                for (staleID, _) in stale {
                    removeConnection(staleID, returnToLocal: false)
                }
                if isActiveScreen(name) {
                    resumeActiveScreen(on: client, name: name)
                }
            }
        case .clipboard(_, _, _, let data):
            guard let protocolMinor = client.protocolMinor,
                  var snapshot = ClipboardPayload.decode(
                      data,
                      allowLegacyNativeFormat:
                          protocolMinor == legacyNativeClipboardProtocolMinorVersion
                  ),
                  case .hostPort(let host, _) = client.connection.endpoint,
                  snapshot.text != nil || snapshot.fileOffer != nil || snapshot.image != nil else {
                return
            }
            if protocolMinor < atomicFileClipboardProtocolMinorVersion {
                snapshot = ClipboardSnapshot(text: snapshot.text)
            }
            onClipboardSnapshot?(
                snapshot,
                ServerClipboardPeer(
                    connectionID: id,
                    host: String(describing: host),
                    protocolMinor: protocolMinor
                )
            )
        case .fileClipboard(let data):
            guard client.protocolMinor.map({
                $0 >= minimumFileClipboardProtocolMinorVersion
            }) == true,
                  let message = try? FileClipboardMessage.decode(data),
                  case .hostPort(let host, _) = client.connection.endpoint,
                  let protocolMinor = client.protocolMinor else {
                return
            }
            onFileClipboardMessage?(
                message,
                ServerClipboardPeer(
                    connectionID: id,
                    host: String(describing: host),
                    protocolMinor: protocolMinor
                )
            )
        default:
            break
        }
    }

    private func removeConnection(_ id: UUID, returnToLocal: Bool = true) {
        guard let client = connections.removeValue(forKey: id) else { return }
        if let protocolMinor = client.protocolMinor,
           protocolMinor >= minimumFileClipboardProtocolMinorVersion,
           case .hostPort(let host, _) = client.connection.endpoint {
            onClipboardPeerDisconnected?(
                ServerClipboardPeer(
                    connectionID: id,
                    host: String(describing: host),
                    protocolMinor: protocolMinor
                )
            )
        }
        client.connection.cancel()
        if returnToLocal, let name = client.name, isActiveScreen(name) {
            returnToLocalScreen()
        }
        if connections.isEmpty, listener != nil {
            updateState(.connecting)
        }
    }

    private func resumeActiveScreen(on client: ClientConnection, name: String) {
        activeScreenName = name
        activeX = min(max(0, activeX), max(0, client.width - 1))
        activeY = min(max(0, activeY), max(0, client.height - 1))
        enterSequence &+= 1
        send(
            message: .enter(
                x: UInt16(clamping: activeX),
                y: UInt16(clamping: activeY),
                seqNum: enterSequence,
                mask: lastModifierMask
            ),
            to: client
        )
    }

    private func processCapturedInput(_ event: MacOSCapturedInputEvent) -> Bool {
        guard let screenLayout else { return false }
        let localScreenName = screenLayout.localScreenName

        if activeScreenName == nil {
            activeScreenName = localScreenName
        }

        switch event {
        case .mouseMovedOnPrimary(let x, let y, let bounds, let modifierMask):
            lastModifierMask = modifierMask
            guard isActiveScreen(localScreenName) else { return false }
            lastLocalBounds = bounds
            return switchFromLocalIfNeeded(
                x: x,
                y: y,
                bounds: bounds,
                modifierMask: modifierMask
            )
        case .mouseMovedOnSecondary(let deltaX, let deltaY, let modifierMask):
            lastModifierMask = modifierMask
            guard !isActiveScreen(localScreenName) else { return false }
            return moveOnRemoteScreen(deltaX: deltaX, deltaY: deltaY, modifierMask: modifierMask)
        case .mouseDown(let button, let modifierMask):
            lastModifierMask = modifierMask
            return sendToActiveRemote(.mouseDown(button: button))
        case .mouseUp(let button, let modifierMask):
            lastModifierMask = modifierMask
            return sendToActiveRemote(.mouseUp(button: button))
        case .mouseWheel(let xDelta, let yDelta, let modifierMask):
            lastModifierMask = modifierMask
            return sendToActiveRemote(.mouseWheel(xDelta: xDelta, yDelta: yDelta))
        case .keyDown(let keyID, let modifierMask, let isRepeat):
            lastModifierMask = modifierMask
            guard !isActiveScreen(localScreenName) else { return false }
            if let keyID {
                let message: Message = isRepeat
                    ? .keyRepeat(key: keyID, mask: modifierMask, count: 1, button: 0)
                    : .keyDown(key: keyID, mask: modifierMask, button: 0)
                _ = sendToActiveRemote(message)
            }
            return true
        case .keyUp(let keyID, let modifierMask):
            lastModifierMask = modifierMask
            guard !isActiveScreen(localScreenName) else { return false }
            if let keyID {
                _ = sendToActiveRemote(.keyUp(key: keyID, mask: modifierMask, button: 0))
            }
            return true
        }
    }

    private func switchFromLocalIfNeeded(
        x: Int32,
        y: Int32,
        bounds: MacOSDisplayBounds,
        modifierMask: UInt16
    ) -> Bool {
        guard let screenLayout,
              let direction = edgeDirection(x: x, y: y, bounds: bounds),
              let neighborName = screenLayout.neighbor(of: screenLayout.localScreenName, toward: direction),
              let target = client(named: neighborName) else { return false }

        let point = mappedEntryPoint(
            direction: direction,
            sourceX: x - bounds.x,
            sourceY: y - bounds.y,
            sourceWidth: bounds.width,
            sourceHeight: bounds.height,
            destinationWidth: target.width,
            destinationHeight: target.height
        )
        enterSequence &+= 1
        send(
            message: .enter(
                x: UInt16(clamping: point.x),
                y: UInt16(clamping: point.y),
                seqNum: enterSequence,
                mask: modifierMask
            ),
            to: target
        )
        activeScreenName = target.name
        activeX = point.x
        activeY = point.y
        inputCapture?.leave()
        return true
    }

    private func moveOnRemoteScreen(deltaX: Int32, deltaY: Int32, modifierMask: UInt16) -> Bool {
        guard let screenLayout,
              let activeName = activeScreenName,
              let current = client(named: activeName) else {
            returnToLocalScreen()
            return false
        }

        activeX = Int32(clamping: Int64(activeX) + Int64(deltaX))
        activeY = Int32(clamping: Int64(activeY) + Int64(deltaY))
        guard let direction = edgeDirection(
            x: activeX,
            y: activeY,
            bounds: MacOSDisplayBounds(x: 0, y: 0, width: current.width, height: current.height),
            outsideOnly: true
        ) else {
            sendActiveMousePosition(to: current)
            return true
        }

        guard let neighborName = screenLayout.neighbor(of: activeName, toward: direction) else {
            clampActivePosition(to: current)
            sendActiveMousePosition(to: current)
            return true
        }

        if neighborName.caseInsensitiveCompare(screenLayout.localScreenName) == .orderedSame {
            send(message: .leave, to: current)
            warpCursorBackToLocal(
                direction: direction,
                sourceWidth: current.width,
                sourceHeight: current.height
            )
            activeScreenName = screenLayout.localScreenName
            return true
        }

        guard let target = client(named: neighborName) else {
            clampActivePosition(to: current)
            sendActiveMousePosition(to: current)
            return true
        }

        let point = mappedEntryPoint(
            direction: direction,
            sourceX: activeX,
            sourceY: activeY,
            sourceWidth: current.width,
            sourceHeight: current.height,
            destinationWidth: target.width,
            destinationHeight: target.height
        )
        send(message: .leave, to: current)
        enterSequence &+= 1
        send(
            message: .enter(
                x: UInt16(clamping: point.x),
                y: UInt16(clamping: point.y),
                seqNum: enterSequence,
                mask: modifierMask
            ),
            to: target
        )
        activeScreenName = target.name
        activeX = point.x
        activeY = point.y
        return true
    }

    private func sendToActiveRemote(_ message: Message) -> Bool {
        guard let screenLayout,
              let activeName = activeScreenName,
              activeName.caseInsensitiveCompare(screenLayout.localScreenName) != .orderedSame,
              let client = client(named: activeName) else { return false }
        send(message: message, to: client)
        return true
    }

    private func sendActiveMousePosition(to client: ClientConnection) {
        send(
            message: .mouseMove(x: UInt16(clamping: activeX), y: UInt16(clamping: activeY)),
            to: client
        )
    }

    private func clampActivePosition(to client: ClientConnection) {
        activeX = min(max(0, activeX), client.width - 1)
        activeY = min(max(0, activeY), client.height - 1)
    }

    private func returnToLocalScreen() {
        activeScreenName = screenLayout?.localScreenName
        inputCapture?.enter()
        if let bounds = lastLocalBounds {
            inputCapture?.warpCursor(
                x: bounds.x + bounds.width / 2,
                y: bounds.y + bounds.height / 2
            )
        }
    }

    private func warpCursorBackToLocal(
        direction: ScreenDirection,
        sourceWidth: Int32,
        sourceHeight: Int32
    ) {
        inputCapture?.enter()
        guard let bounds = lastLocalBounds else { return }
        let xFraction = normalized(activeX, length: sourceWidth)
        let yFraction = normalized(activeY, length: sourceHeight)
        let x: Int32
        let y: Int32
        switch direction {
        case .left:
            x = bounds.x + bounds.width - 2
            y = bounds.y + scaled(yFraction, length: bounds.height)
        case .right:
            x = bounds.x + 1
            y = bounds.y + scaled(yFraction, length: bounds.height)
        case .up:
            x = bounds.x + scaled(xFraction, length: bounds.width)
            y = bounds.y + bounds.height - 2
        case .down:
            x = bounds.x + scaled(xFraction, length: bounds.width)
            y = bounds.y + 1
        }
        inputCapture?.warpCursor(x: x, y: y)
    }

    private func mappedEntryPoint(
        direction: ScreenDirection,
        sourceX: Int32,
        sourceY: Int32,
        sourceWidth: Int32,
        sourceHeight: Int32,
        destinationWidth: Int32,
        destinationHeight: Int32
    ) -> (x: Int32, y: Int32) {
        let xFraction = normalized(sourceX, length: sourceWidth)
        let yFraction = normalized(sourceY, length: sourceHeight)
        switch direction {
        case .left:
            return (destinationWidth - 1, scaled(yFraction, length: destinationHeight))
        case .right:
            return (0, scaled(yFraction, length: destinationHeight))
        case .up:
            return (scaled(xFraction, length: destinationWidth), destinationHeight - 1)
        case .down:
            return (scaled(xFraction, length: destinationWidth), 0)
        }
    }

    private func normalized(_ position: Int32, length: Int32) -> Double {
        guard length > 1 else { return 0 }
        return min(1, max(0, Double(position) / Double(length - 1)))
    }

    private func scaled(_ fraction: Double, length: Int32) -> Int32 {
        guard length > 1 else { return 0 }
        return Int32((fraction * Double(length - 1)).rounded())
    }

    private func edgeDirection(
        x: Int32,
        y: Int32,
        bounds: MacOSDisplayBounds,
        outsideOnly: Bool = false
    ) -> ScreenDirection? {
        let maximumX = bounds.x + bounds.width - 1
        let maximumY = bounds.y + bounds.height - 1
        if outsideOnly {
            if x < bounds.x { return .left }
            if x > maximumX { return .right }
            if y < bounds.y { return .up }
            if y > maximumY { return .down }
        } else {
            if x <= bounds.x { return .left }
            if x >= maximumX { return .right }
            if y <= bounds.y { return .up }
            if y >= maximumY { return .down }
        }
        return nil
    }

    private func client(named name: String) -> ClientConnection? {
        connections.values.first {
            $0.name?.caseInsensitiveCompare(name) == .orderedSame
        }
    }

    private func isActiveScreen(_ name: String) -> Bool {
        activeScreenName?.caseInsensitiveCompare(name) == .orderedSame
    }
}
