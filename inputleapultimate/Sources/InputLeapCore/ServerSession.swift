import Foundation
import Network
import InputLeapProtocol
import InputLeapPlatform

public final class ServerSession: @unchecked Sendable {
    private final class ClientConnection: @unchecked Sendable {
        let connection: NWConnection
        let filter = PacketStreamFilter()

        init(_ connection: NWConnection) {
            self.connection = connection
        }
    }

    private var listener: NWListener?
    private var connections: [UUID: ClientConnection] = [:]
    private let queue = DispatchQueue(label: "inputleap.server.queue")
    private let tlsConfiguration: ControlTLSConfiguration?

    public private(set) var state: SessionState = .disconnected
    public var usesTLS: Bool { tlsConfiguration != nil }
    public var onStateChanged: ((SessionState) -> Void)?

    public init(tlsConfiguration: ControlTLSConfiguration? = nil) {
        self.tlsConfiguration = tlsConfiguration
    }

    public func start(port: UInt16 = 24800) throws {
        let endpointPort = NWEndpoint.Port(rawValue: port) ?? 24800
        let listener = try NWListener(using: makeControlParameters(tlsConfiguration), on: endpointPort)
        self.listener = listener

        listener.newConnectionHandler = { [weak self] conn in
            self?.handleNewConnection(conn)
        }

        listener.stateUpdateHandler = { [weak self] state in
            switch state {
            case .ready:
                self?.updateState(.connecting)
            case .failed(let err):
                self?.updateState(.failed(err.localizedDescription))
            case .cancelled:
                self?.updateState(.disconnected)
            default:
                break
            }
        }

        listener.start(queue: queue)
    }

    public func stop() {
        let activeConnections = connections.values
        connections.removeAll()
        listener?.cancel()
        listener = nil
        activeConnections.forEach { $0.connection.cancel() }
        updateState(.disconnected)
    }

    private func updateState(_ newState: SessionState) {
        self.state = newState
        onStateChanged?(newState)
    }

    private func handleNewConnection(_ conn: NWConnection) {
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
        send(message: .hello(major: 1, minor: 6), to: client)
        updateState(.handshaking)
    }

    public func send(message: Message) {
        connections.values.forEach { send(message: message, to: $0) }
    }

    private func send(message: Message, to client: ClientConnection) {
        let data = message.encodeFramed()
        client.connection.send(content: data, completion: .contentProcessed({ _ in }))
    }

    private func receiveLoop(_ client: ClientConnection, id: UUID) {
        client.connection.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, _, isComplete, error in
            guard let self = self else { return }
            guard self.connections[id] === client else { return }

            if let data = data, !data.isEmpty {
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
                handleMessage(message, from: client)
            } catch {
                print("Server parse error: \(error)")
                removeConnection(id)
                return false
            }
        }
        return true
    }

    private func handleMessage(_ msg: Message, from client: ClientConnection) {
        switch msg {
        case .helloBack:
            send(message: .queryInfo, to: client)
        case .info:
            send(message: .infoAck, to: client)
            send(message: .setOptions(options: []), to: client)
            updateState(.ready)
        default:
            break
        }
    }

    private func removeConnection(_ id: UUID) {
        guard let client = connections.removeValue(forKey: id) else { return }
        client.connection.cancel()
        if connections.isEmpty, listener != nil {
            updateState(.connecting)
        }
    }
}
