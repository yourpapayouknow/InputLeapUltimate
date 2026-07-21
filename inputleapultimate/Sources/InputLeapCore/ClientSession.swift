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

public final class ClientSession: @unchecked Sendable {
    private var connection: NWConnection?
    private let queue = DispatchQueue(label: "inputleap.client.queue")
    private let filter = PacketStreamFilter()
    private let injector = MacOSInputInjector()
    private let pasteboard = MacOSPasteboardManager()
    private let clientName: String

    public private(set) var state: SessionState = .disconnected
    public var onStateChanged: ((SessionState) -> Void)?

    public init(clientName: String = "mac") {
        self.clientName = clientName
    }

    public func connect(host: String, port: UInt16 = 24800) {
        let endpointHost = NWEndpoint.Host(host)
        let endpointPort = NWEndpoint.Port(rawValue: port) ?? 24800
        let conn = NWConnection(host: endpointHost, port: endpointPort, using: .tcp)
        self.connection = conn

        updateState(.connecting)

        conn.stateUpdateHandler = { [weak self] connState in
            guard let self = self else { return }
            switch connState {
            case .ready:
                self.updateState(.handshaking)
                self.receiveLoop()
            case .failed(let error):
                self.updateState(.failed(error.localizedDescription))
            case .cancelled:
                self.updateState(.disconnected)
            default:
                break
            }
        }

        conn.start(queue: queue)
    }

    public func disconnect() {
        connection?.cancel()
        connection = nil
        updateState(.disconnected)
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

    private func receiveLoop() {
        guard let conn = connection else { return }
        conn.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, context, isComplete, error in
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
                print("Protocol parse error: \(error)")
                updateState(.failed("\(error)"))
                break
            }
        }
    }

    private func handleMessage(_ msg: Message) {
        switch msg {
        case .hello(let major, let minor):
            send(message: .helloBack(major: major, minor: minor, clientName: clientName))
        case .queryInfo:
            send(message: .info(x: 0, y: 0, w: 1920, h: 1080, warp: 0, mx: 960, my: 540))
        case .infoAck:
            break
        case .setOptions:
            updateState(.ready)
        case .keepAlive:
            send(message: .keepAlive)
            send(message: .noOp)
        case .keyDown(let key, let mask, _):
            injector.postKeyDown(keyID: key, mask: mask)
        case .keyUp(let key, let mask, _):
            injector.postKeyUp(keyID: key, mask: mask)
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
            if let text = pasteboard.unmarshallTextPayload(data) {
                pasteboard.setText(text)
            }
        default:
            break
        }
    }
}
