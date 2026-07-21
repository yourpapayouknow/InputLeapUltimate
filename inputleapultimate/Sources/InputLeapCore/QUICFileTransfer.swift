import Foundation
import Network
import CryptoKit
import Security

func sha256Hex(ofFileAt url: URL, chunkSize: Int = 1024 * 1024) throws -> String {
    let handle = try FileHandle(forReadingFrom: url)
    defer { try? handle.close() }

    var hasher = SHA256()
    while let data = try handle.read(upToCount: chunkSize), !data.isEmpty {
        hasher.update(data: data)
    }
    return hasher.finalize().map { String(format: "%02x", $0) }.joined()
}

public struct FileManifest: Codable, Equatable, Sendable {
    public let fileName: String
    public let relativePath: String
    public let fileSize: UInt64
    public let sha256: String

    public init(fileName: String, relativePath: String, fileSize: UInt64, sha256: String) {
        self.fileName = fileName
        self.relativePath = relativePath
        self.fileSize = fileSize
        self.sha256 = sha256
    }
}

public enum QUICFileMessage: Codable, Equatable, Sendable {
    case offer(manifest: [FileManifest])
    case accept
    case reject(reason: String)
    case chunk(offset: UInt64, data: Data)
    case complete(sha256: String)
    case cancel
}

public final class QUICFileTransferSender: @unchecked Sendable {
    private var connection: NWConnection?
    private let queue = DispatchQueue(label: "inputleap.quic.sender")

    public init() {}

    public func sendFile(at fileURL: URL, host: String, port: UInt16 = 24801) async throws {
        let quicOptions = NWProtocolQUIC.Options(alpn: ["inputleap-file"])
        let secOptions = quicOptions.securityProtocolOptions
        sec_protocol_options_set_peer_authentication_required(secOptions, false)
        sec_protocol_options_set_verify_block(secOptions, { _, _, completion in
            completion(true)
        }, queue)

        let params = NWParameters(quic: quicOptions)
        let endpointHost = NWEndpoint.Host(host)
        let endpointPort = NWEndpoint.Port(rawValue: port) ?? 24801

        let conn = NWConnection(host: endpointHost, port: endpointPort, using: params)
        self.connection = conn

        return try await withCheckedThrowingContinuation { continuation in
            conn.stateUpdateHandler = { state in
                switch state {
                case .ready:
                    Task {
                        do {
                            try await self.performFileTransfer(fileURL: fileURL, conn: conn)
                            continuation.resume()
                        } catch {
                            continuation.resume(throwing: error)
                        }
                    }
                case .failed(let err):
                    continuation.resume(throwing: err)
                default:
                    break
                }
            }
            conn.start(queue: queue)
        }
    }

    private func performFileTransfer(fileURL: URL, conn: NWConnection) async throws {
        let resourceValues = try fileURL.resourceValues(forKeys: [.fileSizeKey])
        guard let fileSize = resourceValues.fileSize else {
            throw CocoaError(.fileReadUnknown)
        }
        let shaStr = try sha256Hex(ofFileAt: fileURL)

        let manifest = FileManifest(
            fileName: fileURL.lastPathComponent,
            relativePath: fileURL.lastPathComponent,
            fileSize: UInt64(fileSize),
            sha256: shaStr
        )

        let offerMsg = QUICFileMessage.offer(manifest: [manifest])
        try await sendMessage(offerMsg, over: conn)

        // Read response
        let respData = try await receiveMessageData(from: conn)
        let resp = try JSONDecoder().decode(QUICFileMessage.self, from: respData)

        guard case .accept = resp else {
            throw NSError(domain: "QUICFileTransfer", code: 2, userInfo: [NSLocalizedDescriptionKey: "Transfer rejected by remote receiver"])
        }

        // Send file in 64 KiB chunks
        let chunkSize = 64 * 1024
        var offset: UInt64 = 0
        let fileHandle = try FileHandle(forReadingFrom: fileURL)
        defer { try? fileHandle.close() }

        while let data = try fileHandle.read(upToCount: chunkSize), !data.isEmpty {
            let chunkMsg = QUICFileMessage.chunk(offset: offset, data: data)
            try await sendMessage(chunkMsg, over: conn)
            offset += UInt64(data.count)
        }

        let completeMsg = QUICFileMessage.complete(sha256: shaStr)
        try await sendMessage(completeMsg, over: conn)
        conn.cancel()
    }

    private func sendMessage(_ msg: QUICFileMessage, over conn: NWConnection) async throws {
        let jsonData = try JSONEncoder().encode(msg)
        var len = UInt32(jsonData.count).bigEndian
        var framed = Data()
        withUnsafeBytes(of: &len) { framed.append(contentsOf: $0) }
        framed.append(jsonData)

        return try await withCheckedThrowingContinuation { continuation in
            conn.send(content: framed, completion: .contentProcessed({ error in
                if let error = error {
                    continuation.resume(throwing: error)
                } else {
                    continuation.resume()
                }
            }))
        }
    }

    private func receiveMessageData(from conn: NWConnection) async throws -> Data {
        return try await withCheckedThrowingContinuation { continuation in
            conn.receive(minimumIncompleteLength: 4, maximumLength: 4) { lenData, _, _, err in
                if let err = err {
                    continuation.resume(throwing: err)
                    return
                }
                guard let lenData = lenData, lenData.count == 4 else {
                    continuation.resume(throwing: NSError(domain: "QUIC", code: 3, userInfo: nil))
                    return
                }
                let b0 = UInt32(lenData[0])
                let b1 = UInt32(lenData[1])
                let b2 = UInt32(lenData[2])
                let b3 = UInt32(lenData[3])
                let length = Int((b0 << 24) | (b1 << 16) | (b2 << 8) | b3)

                conn.receive(minimumIncompleteLength: length, maximumLength: length) { bodyData, _, _, err in
                    if let err = err {
                        continuation.resume(throwing: err)
                    } else if let bodyData = bodyData {
                        continuation.resume(returning: bodyData)
                    } else {
                        continuation.resume(throwing: NSError(domain: "QUIC", code: 4, userInfo: nil))
                    }
                }
            }
        }
    }
}

public final class QUICFileTransferReceiver: @unchecked Sendable {
    private var listener: NWListener?
    private let queue = DispatchQueue(label: "inputleap.quic.receiver")
    private let destinationDirectory: URL

    public init(destinationDirectory: URL = FileManager.default.temporaryDirectory) {
        self.destinationDirectory = destinationDirectory
    }

    public func start(port: UInt16 = 24801) throws {
        let quicOptions = NWProtocolQUIC.Options(alpn: ["inputleap-file"])
        let secOptions = quicOptions.securityProtocolOptions
        sec_protocol_options_set_peer_authentication_required(secOptions, false)
        sec_protocol_options_set_verify_block(secOptions, { _, _, completion in
            completion(true)
        }, queue)

        let params = NWParameters(quic: quicOptions)
        let endpointPort = NWEndpoint.Port(rawValue: port) ?? 24801
        let listener = try NWListener(using: params, on: endpointPort)
        self.listener = listener

        listener.newConnectionHandler = { [weak self] conn in
            self?.handleConnection(conn)
        }

        listener.start(queue: queue)
    }

    public func stop() {
        listener?.cancel()
        listener = nil
    }

    private func handleConnection(_ conn: NWConnection) {
        conn.stateUpdateHandler = { state in
            if case .ready = state {
                Task {
                    do {
                        try await self.processIncomingTransfer(over: conn)
                    } catch {
                        print("QUIC transfer error: \(error)")
                    }
                }
            }
        }
        conn.start(queue: queue)
    }

    private func processIncomingTransfer(over conn: NWConnection) async throws {
        // Read offer
        let offerData = try await receiveMessageData(from: conn)
        let offerMsg = try JSONDecoder().decode(QUICFileMessage.self, from: offerData)

        guard case .offer(let manifestList) = offerMsg, let manifest = manifestList.first else {
            let rejectMsg = QUICFileMessage.reject(reason: "Invalid offer")
            try await sendMessage(rejectMsg, over: conn)
            conn.cancel()
            return
        }

        // Sanitize path (prevent path traversal)
        let safeFileName = (manifest.fileName as NSString).lastPathComponent
        guard !safeFileName.isEmpty && safeFileName != ".." && safeFileName != "." else {
            let rejectMsg = QUICFileMessage.reject(reason: "Unsafe file name")
            try await sendMessage(rejectMsg, over: conn)
            conn.cancel()
            return
        }

        // Accept transfer
        let acceptMsg = QUICFileMessage.accept
        try await sendMessage(acceptMsg, over: conn)

        // Temporary file
        let tempURL = destinationDirectory.appendingPathComponent(".inputleap_tmp_\(UUID().uuidString)")
        let finalURL = destinationDirectory.appendingPathComponent(safeFileName)

        FileManager.default.createFile(atPath: tempURL.path, contents: nil)
        let fileHandle = try FileHandle(forWritingTo: tempURL)

        defer {
            try? fileHandle.close()
        }

        while true {
            let msgData = try await receiveMessageData(from: conn)
            let msg = try JSONDecoder().decode(QUICFileMessage.self, from: msgData)

            switch msg {
            case .chunk(let offset, let data):
                try fileHandle.seek(toOffset: offset)
                try fileHandle.write(contentsOf: data)
            case .complete(let expectedSHA):
                try fileHandle.synchronize()
                let actualSHA = try sha256Hex(ofFileAt: tempURL)

                if actualSHA == expectedSHA {
                    try? FileManager.default.removeItem(at: finalURL)
                    try FileManager.default.moveItem(at: tempURL, to: finalURL)
                    print("[QUIC Receiver] File successfully received and verified: \(finalURL.path)")
                } else {
                    try? FileManager.default.removeItem(at: tempURL)
                    print("[QUIC Receiver] SHA256 mismatch for received file!")
                }
                return
            case .cancel:
                try? FileManager.default.removeItem(at: tempURL)
                return
            default:
                break
            }
        }
    }

    private func sendMessage(_ msg: QUICFileMessage, over conn: NWConnection) async throws {
        let jsonData = try JSONEncoder().encode(msg)
        var len = UInt32(jsonData.count).bigEndian
        var framed = Data()
        withUnsafeBytes(of: &len) { framed.append(contentsOf: $0) }
        framed.append(jsonData)

        return try await withCheckedThrowingContinuation { continuation in
            conn.send(content: framed, completion: .contentProcessed({ error in
                if let error = error {
                    continuation.resume(throwing: error)
                } else {
                    continuation.resume()
                }
            }))
        }
    }

    private func receiveMessageData(from conn: NWConnection) async throws -> Data {
        return try await withCheckedThrowingContinuation { continuation in
            conn.receive(minimumIncompleteLength: 4, maximumLength: 4) { lenData, _, _, err in
                if let err = err {
                    continuation.resume(throwing: err)
                    return
                }
                guard let lenData = lenData, lenData.count == 4 else {
                    continuation.resume(throwing: NSError(domain: "QUIC", code: 3, userInfo: nil))
                    return
                }
                let b0 = UInt32(lenData[0])
                let b1 = UInt32(lenData[1])
                let b2 = UInt32(lenData[2])
                let b3 = UInt32(lenData[3])
                let length = Int((b0 << 24) | (b1 << 16) | (b2 << 8) | b3)

                conn.receive(minimumIncompleteLength: length, maximumLength: length) { bodyData, _, _, err in
                    if let err = err {
                        continuation.resume(throwing: err)
                    } else if let bodyData = bodyData {
                        continuation.resume(returning: bodyData)
                    } else {
                        continuation.resume(throwing: NSError(domain: "QUIC", code: 4, userInfo: nil))
                    }
                }
            }
        }
    }
}
