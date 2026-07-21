import Foundation
import Network
import InputLeapProtocol
import InputLeapPlatform

public final class ServerSession: @unchecked Sendable {
    private var listener: NWListener?
    private var activeConnection: NWConnection?
    private let queue = DispatchQueue(label: "inputleap.server.queue")
    private let filter = PacketStreamFilter()

    public private(set) var state: SessionState = .disconnected
    public var onStateChanged: ((SessionState) -> Void)?

    public init() {}

    public func start(port: UInt16 = 24800) throws {
        let endpointPort = NWEndpoint.Port(rawValue: port) ?? 24800
        let listener = try NWListener(using: .tcp, on: endpointPort)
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
        activeConnection?.cancel()
        listener?.cancel()
        activeConnection = nil
        listener = nil
        updateState(.disconnected)
    }

    private func updateState(_ newState: SessionState) {
        self.state = newState
        onStateChanged?(newState)
    }

    private func handleNewConnection(_ conn: NWConnection) {
        activeConnection = conn
        conn.stateUpdateHandler = { [weak self] state in
            if case .ready = state {
                self?.startHandshake()
                self?.receiveLoop()
            }
        }
        conn.start(queue: queue)
    }

    private func startHandshake() {
        send(message: .hello(major: 1, minor: 6))
        updateState(.handshaking)
    }

    public func send(message: Message) {
        guard let conn = activeConnection else { return }
        let data = message.encodeFramed()
        conn.send(content: data, completion: .contentProcessed({ _ in }))
    }

    private func receiveLoop() {
        guard let conn = activeConnection else { return }
        conn.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, _, isComplete, error in
            guard let self = self else { return }

            if let data = data, !data.isEmpty {
                self.filter.append(data)
                self.processPackets()
            }

            if isComplete {
                self.updateState(.disconnected)
            } else if let error = error {
                self.updateState(.failed(error.localizedDescription))
            } else {
                self.receiveLoop()
            }
        }
    }

    private func processPackets() {
        while true {
            do {
                guard let payload = try filter.popNextPacket() else { break }
                let message = try Message.decode(payload: payload)
                handleMessage(message)
            } catch {
                print("Server parse error: \(error)")
                break
            }
        }
    }

    private func handleMessage(_ msg: Message) {
        switch msg {
        case .helloBack:
            send(message: .queryInfo)
        case .info:
            send(message: .infoAck)
            send(message: .setOptions(options: []))
            updateState(.ready)
        default:
            break
        }
    }
}
