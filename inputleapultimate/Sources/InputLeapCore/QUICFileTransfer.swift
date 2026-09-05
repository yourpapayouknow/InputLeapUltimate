import Foundation
import Network
import CryptoKit
import Security

enum QUICTransferError: Error {
    case invalidMessageLength
    case invalidManifest
    case invalidChunk
    case checksumMismatch
    case invalidCertificateFingerprint
    case invalidIdentity
}

let quicMaximumMessageSize = 1024 * 1024
let quicChunkSize = 64 * 1024
let quicIdleTimeoutMilliseconds = 30_000
let quicFileTransferMaximumBytesPerSecond: UInt64 = 60 * 1024 * 1024
let quicFileTransferPacingWindowBytes: UInt64 = 256 * 1024

func quicFileTransferPacingDelayNanoseconds(
    sentBytes: UInt64,
    elapsedNanoseconds: UInt64
) -> UInt64 {
    let seconds = sentBytes / quicFileTransferMaximumBytesPerSecond
    let remainder = sentBytes % quicFileTransferMaximumBytesPerSecond
    let targetNanoseconds = seconds * 1_000_000_000
        + remainder * 1_000_000_000 / quicFileTransferMaximumBytesPerSecond
    return targetNanoseconds > elapsedNanoseconds
        ? targetNanoseconds - elapsedNanoseconds
        : 0
}

func makeFileTransferQUICOptions() -> NWProtocolQUIC.Options {
    let options = NWProtocolQUIC.Options(alpn: ["inputleap-file"])
    // Open an explicit bidirectional byte stream for non-Apple QUIC peers.
    options.direction = .bidirectional
    options.isDatagram = false
    options.idleTimeout = quicIdleTimeoutMilliseconds
    return options
}

func validatedQUICCertificateFingerprint(_ fingerprint: Data) throws -> Data {
    guard fingerprint.count == SHA256.byteCount else {
        throw QUICTransferError.invalidCertificateFingerprint
    }
    return fingerprint
}

func validatedQUICCertificateFingerprints(_ fingerprints: [Data]) throws -> [Data] {
    guard !fingerprints.isEmpty else { throw QUICTransferError.invalidCertificateFingerprint }
    return try fingerprints.map(validatedQUICCertificateFingerprint)
}

func constantTimeEqual(_ lhs: Data, _ rhs: Data) -> Bool {
    guard lhs.count == rhs.count else { return false }
    var difference: UInt8 = 0
    for (left, right) in zip(lhs, rhs) {
        difference |= left ^ right
    }
    return difference == 0
}

func configureQUICMutualTLS(
    _ options: sec_protocol_options_t,
    identity: ControlTLSIdentity,
    trustedPeerCertificateSHA256: [Data],
    queue: DispatchQueue
) throws {
    let expectedFingerprints = try validatedQUICCertificateFingerprints(trustedPeerCertificateSHA256)
    try identity.unlockForTLS()
    guard let protocolIdentity = sec_identity_create(identity.identity) else {
        throw QUICTransferError.invalidIdentity
    }

    sec_protocol_options_set_local_identity(options, protocolIdentity)
    sec_protocol_options_set_peer_authentication_required(options, true)
    sec_protocol_options_set_verify_block(options, { _, trust, completion in
        guard let actualFingerprint = peerCertificateSHA256(trust) else {
            completion(false)
            return
        }
        completion(expectedFingerprints.contains { constantTimeEqual(actualFingerprint, $0) })
    }, queue)
}

func validatedQUICMessageLength(_ data: Data, maximum: Int = quicMaximumMessageSize) throws -> Int {
    guard data.count == 4 else { throw QUICTransferError.invalidMessageLength }
    let length = Int(
        (UInt32(data[0]) << 24) |
        (UInt32(data[1]) << 16) |
        (UInt32(data[2]) << 8) |
        UInt32(data[3])
    )
    guard length > 0, length <= maximum else { throw QUICTransferError.invalidMessageLength }
    return length
}

private func sendQUICMessage(_ message: QUICFileMessage, over connection: NWConnection) async throws {
    let jsonData = try JSONEncoder().encode(message)
    guard jsonData.count <= quicMaximumMessageSize else { throw QUICTransferError.invalidMessageLength }
    var length = UInt32(jsonData.count).bigEndian
    var framed = Data()
    withUnsafeBytes(of: &length) { framed.append(contentsOf: $0) }
    framed.append(jsonData)

    return try await withCheckedThrowingContinuation { continuation in
        connection.send(content: framed, completion: .contentProcessed({ error in
            if let error {
                continuation.resume(throwing: error)
            } else {
                continuation.resume()
            }
        }))
    }
}

private func receiveQUICMessageData(from connection: NWConnection) async throws -> Data {
    return try await withCheckedThrowingContinuation { continuation in
        connection.receive(minimumIncompleteLength: 4, maximumLength: 4) { lengthData, _, _, error in
            if let error {
                continuation.resume(throwing: error)
                return
            }
            guard let lengthData else {
                continuation.resume(throwing: QUICTransferError.invalidMessageLength)
                return
            }
            let length: Int
            do {
                length = try validatedQUICMessageLength(lengthData)
            } catch {
                continuation.resume(throwing: error)
                return
            }

            connection.receive(minimumIncompleteLength: length, maximumLength: length) { bodyData, _, _, error in
                if let error {
                    continuation.resume(throwing: error)
                } else if let bodyData, bodyData.count == length {
                    continuation.resume(returning: bodyData)
                } else {
                    continuation.resume(throwing: QUICTransferError.invalidMessageLength)
                }
            }
        }
    }
}

func performQUICFileIO<T: Sendable>(
    _ operation: @escaping @Sendable () throws -> T
) async throws -> T {
    try Task.checkCancellation()
    let value: T = try await withCheckedThrowingContinuation { continuation in
        DispatchQueue.global(qos: .utility).async {
            do {
                continuation.resume(returning: try operation())
            } catch {
                continuation.resume(throwing: error)
            }
        }
    }
    try Task.checkCancellation()
    return value
}

func nextQUICReceivedSize(offset: UInt64, dataCount: Int, receivedSize: UInt64, fileSize: UInt64) -> UInt64? {
    guard offset == receivedSize, dataCount <= quicChunkSize else { return nil }
    let (nextSize, overflow) = receivedSize.addingReportingOverflow(UInt64(dataCount))
    guard !overflow, nextSize <= fileSize else { return nil }
    return nextSize
}

func quicTransferDestinationDirectory(
    base: URL,
    transferID: UUID?,
    delayedCacheDirectory: URL? = nil
) -> URL {
    guard let transferID else { return base }
    return (delayedCacheDirectory
            ?? base.appendingPathComponent(".inputleap-cache", isDirectory: true))
        .appendingPathComponent(transferID.uuidString, isDirectory: true)
}

private func sha256HexBlocking(ofFileAt url: URL, chunkSize: Int) throws -> String {
    let handle = try FileHandle(forReadingFrom: url)
    defer { try? handle.close() }

    var hasher = SHA256()
    while let data = try autoreleasepool(invoking: {
        try handle.read(upToCount: chunkSize)
    }), !data.isEmpty {
        try Task.checkCancellation()
        hasher.update(data: data)
    }
    return hasher.finalize().map { String(format: "%02x", $0) }.joined()
}

func sha256HexAsync(ofFileAt url: URL, chunkSize: Int = 1024 * 1024) async throws -> String {
    let worker = Task.detached(priority: .utility) {
        try sha256HexBlocking(ofFileAt: url, chunkSize: chunkSize)
    }
    return try await withTaskCancellationHandler(operation: {
        try Task.checkCancellation()
        return try await worker.value
    }, onCancel: {
        worker.cancel()
    })
}

public struct FileManifest: Codable, Equatable, Sendable {
    public let fileName: String
    public let relativePath: String
    public let fileSize: UInt64
    public let sha256: String
    public let transferID: UUID?

    public init(
        fileName: String,
        relativePath: String,
        fileSize: UInt64,
        sha256: String,
        transferID: UUID? = nil
    ) {
        self.fileName = fileName
        self.relativePath = relativePath
        self.fileSize = fileSize
        self.sha256 = sha256
        self.transferID = transferID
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
    private let queue = DispatchQueue(label: "inputleap.quic.sender")
    private let identity: ControlTLSIdentity
    private let trustedPeerCertificateSHA256: [Data]

    public init(identity: ControlTLSIdentity, trustedPeerCertificateSHA256: [Data]) throws {
        self.identity = identity
        self.trustedPeerCertificateSHA256 = try validatedQUICCertificateFingerprints(trustedPeerCertificateSHA256)
    }

    public func sendFile(
        at fileURL: URL,
        host: String,
        port: UInt16 = 24801,
        transferID: UUID? = nil
    ) async throws {
        let quicOptions = makeFileTransferQUICOptions()
        let secOptions = quicOptions.securityProtocolOptions
        try configureQUICMutualTLS(
            secOptions,
            identity: identity,
            trustedPeerCertificateSHA256: trustedPeerCertificateSHA256,
            queue: queue
        )

        let params = NWParameters(quic: quicOptions)
        let endpointHost = NWEndpoint.Host(host)
        let endpointPort = NWEndpoint.Port(rawValue: port) ?? 24801

        let conn = NWConnection(host: endpointHost, port: endpointPort, using: params)

        return try await withTaskCancellationHandler(operation: {
            try await waitUntilReady(conn)
            defer { conn.cancel() }
            try Task.checkCancellation()
            try await performFileTransfer(
                fileURL: fileURL,
                transferID: transferID,
                conn: conn
            )
        }, onCancel: {
            conn.cancel()
        })
    }

    private func waitUntilReady(_ conn: NWConnection) async throws {
        try await withCheckedThrowingContinuation { continuation in
            conn.stateUpdateHandler = { state in
                switch state {
                case .ready:
                    conn.stateUpdateHandler = nil
                    continuation.resume()
                case .failed(let err):
                    conn.stateUpdateHandler = nil
                    conn.cancel()
                    continuation.resume(throwing: err)
                case .cancelled:
                    conn.stateUpdateHandler = nil
                    continuation.resume(throwing: CancellationError())
                default:
                    break
                }
            }
            conn.start(queue: queue)
        }
    }

    private func performFileTransfer(
        fileURL: URL,
        transferID: UUID?,
        conn: NWConnection
    ) async throws {
        let resourceValues = try fileURL.resourceValues(forKeys: [.fileSizeKey])
        guard let fileSize = resourceValues.fileSize else {
            throw CocoaError(.fileReadUnknown)
        }
        guard fileSize <= 256 * 1024 * 1024 else {
            throw NSError(domain: "QUICFileTransfer", code: 3, userInfo: [NSLocalizedDescriptionKey: "File size exceeds 256MiB limit"])
        }
        let shaStr = try await sha256HexAsync(ofFileAt: fileURL)

        let manifest = FileManifest(
            fileName: fileURL.lastPathComponent,
            relativePath: fileURL.lastPathComponent,
            fileSize: UInt64(fileSize),
            sha256: shaStr,
            transferID: transferID
        )

        let offerMsg = QUICFileMessage.offer(manifest: [manifest])
        try await sendQUICMessage(offerMsg, over: conn)

        // Read response
        let respData = try await receiveQUICMessageData(from: conn)
        let resp = try JSONDecoder().decode(QUICFileMessage.self, from: respData)

        switch resp {
        case .accept:
            break
        case .reject(let reason):
            throw NSError(domain: "QUICFileTransfer", code: 2, userInfo: [NSLocalizedDescriptionKey: reason])
        default:
            throw QUICTransferError.invalidManifest
        }

        // Send file in 64 KiB chunks
        var offset: UInt64 = 0
        let transferStart = DispatchTime.now().uptimeNanoseconds
        let fileHandle = try FileHandle(forReadingFrom: fileURL)
        defer { try? fileHandle.close() }

        while true {
            let data = try await performQUICFileIO {
                try fileHandle.read(upToCount: quicChunkSize)
            }
            guard let data, !data.isEmpty else { break }
            let chunkMsg = QUICFileMessage.chunk(offset: offset, data: data)
            try await sendQUICMessage(chunkMsg, over: conn)
            offset += UInt64(data.count)
            if offset % quicFileTransferPacingWindowBytes == 0
                || offset == UInt64(fileSize) {
                let elapsed = DispatchTime.now().uptimeNanoseconds - transferStart
                let delay = quicFileTransferPacingDelayNanoseconds(
                    sentBytes: offset,
                    elapsedNanoseconds: elapsed
                )
                if delay > 0 {
                    try await Task.sleep(nanoseconds: delay)
                }
            }
        }

        let completeMsg = QUICFileMessage.complete(sha256: shaStr)
        try await sendQUICMessage(completeMsg, over: conn)

        let acknowledgementData = try await receiveQUICMessageData(from: conn)
        let acknowledgement = try JSONDecoder().decode(QUICFileMessage.self, from: acknowledgementData)
        guard case .complete(let receivedSHA) = acknowledgement,
              receivedSHA == shaStr else { throw QUICTransferError.checksumMismatch }
    }

}

public final class QUICFileTransferReceiver: @unchecked Sendable {
    private var listener: NWListener?
    private let queue = DispatchQueue(label: "inputleap.quic.receiver")
    private var isRunning = false
    private var connections: [ObjectIdentifier: NWConnection] = [:]
    private var transferTasks: [ObjectIdentifier: Task<Void, Never>] = [:]
    private let destinationDirectory: URL
    private let delayedCacheDirectory: URL?
    private let maximumFileSize: UInt64
    private let identity: ControlTLSIdentity
    private let trustedPeerCertificateSHA256: [Data]
    private let onFileReceived: @Sendable (UUID?, URL) -> Void

    public init(
        destinationDirectory: URL = FileManager.default.temporaryDirectory,
        delayedCacheDirectory: URL? = nil,
        maximumFileSize: UInt64 = 256 * 1024 * 1024,
        identity: ControlTLSIdentity,
        trustedPeerCertificateSHA256: [Data],
        onFileReceived: @escaping @Sendable (UUID?, URL) -> Void = { _, _ in }
    ) throws {
        self.destinationDirectory = destinationDirectory
        self.delayedCacheDirectory = delayedCacheDirectory
        self.maximumFileSize = maximumFileSize
        self.identity = identity
        self.trustedPeerCertificateSHA256 = try validatedQUICCertificateFingerprints(trustedPeerCertificateSHA256)
        self.onFileReceived = onFileReceived
    }

    public func start(port: UInt16 = 24801) throws {
        let quicOptions = makeFileTransferQUICOptions()
        let secOptions = quicOptions.securityProtocolOptions
        try configureQUICMutualTLS(
            secOptions,
            identity: identity,
            trustedPeerCertificateSHA256: trustedPeerCertificateSHA256,
            queue: queue
        )

        let params = NWParameters(quic: quicOptions)
        let endpointPort = NWEndpoint.Port(rawValue: port) ?? 24801
        let listener = try NWListener(using: params, on: endpointPort)
        queue.sync {
            self.listener = listener
            isRunning = true
        }

        listener.newConnectionHandler = { [weak self] conn in
            self?.handleConnection(conn)
        }

        listener.start(queue: queue)
    }

    public func stop() {
        let work = queue.sync {
            isRunning = false
            listener?.cancel()
            listener = nil
            let work = (Array(connections.values), Array(transferTasks.values))
            connections.removeAll()
            transferTasks.removeAll()
            return work
        }
        work.1.forEach { $0.cancel() }
        work.0.forEach { $0.cancel() }
    }

    private func handleConnection(_ conn: NWConnection) {
        guard isRunning else {
            conn.cancel()
            return
        }
        do {
            try identity.unlockForTLS()
        } catch {
            conn.cancel()
            return
        }
        let id = ObjectIdentifier(conn)
        connections[id] = conn
        conn.stateUpdateHandler = { [weak self] state in
            guard let self else { return }
            guard isRunning else {
                connections.removeValue(forKey: id)
                conn.cancel()
                return
            }
            switch state {
            case .ready:
                conn.stateUpdateHandler = nil
                let task = Task {
                    defer { conn.cancel() }
                    defer {
                        self.queue.async {
                            self.connections.removeValue(forKey: id)
                            self.transferTasks.removeValue(forKey: id)
                        }
                    }
                    do {
                        try await self.processIncomingTransfer(over: conn)
                    } catch {
                        if Task.isCancelled || error is CancellationError {
                            return
                        }
                        if let networkError = error as? NWError,
                           case .posix(.ENOTCONN) = networkError {
                            return
                        }
                        print("QUIC transfer error: \(error)")
                    }
                }
                transferTasks[id] = task
            case .failed, .cancelled:
                connections.removeValue(forKey: id)
                transferTasks.removeValue(forKey: id)?.cancel()
            default:
                break
            }
        }
        conn.start(queue: queue)
    }

    private func processIncomingTransfer(over conn: NWConnection) async throws {
        // Read offer
        let offerData = try await receiveQUICMessageData(from: conn)
        let offerMsg = try JSONDecoder().decode(QUICFileMessage.self, from: offerData)

        guard case .offer(let manifestList) = offerMsg,
              manifestList.count == 1,
              let manifest = manifestList.first,
              manifest.fileSize <= maximumFileSize else {
            let rejectMsg = QUICFileMessage.reject(reason: "Invalid offer")
            try await sendQUICMessage(rejectMsg, over: conn)
            return
        }

        // Sanitize path (prevent path traversal)
        let safeFileName = (manifest.fileName as NSString).lastPathComponent
        guard !safeFileName.isEmpty && safeFileName != ".." && safeFileName != "." else {
            let rejectMsg = QUICFileMessage.reject(reason: "Unsafe file name")
            try await sendQUICMessage(rejectMsg, over: conn)
            return
        }

        let transferDirectory = quicTransferDestinationDirectory(
            base: destinationDirectory,
            transferID: manifest.transferID,
            delayedCacheDirectory: delayedCacheDirectory
        )
        try FileManager.default.createDirectory(
            at: transferDirectory,
            withIntermediateDirectories: true
        )

        // Accept transfer
        let acceptMsg = QUICFileMessage.accept
        try await sendQUICMessage(acceptMsg, over: conn)

        // Temporary file
        let tempURL = transferDirectory.appendingPathComponent(".inputleap_tmp_\(UUID().uuidString)")
        let finalURL = transferDirectory.appendingPathComponent(safeFileName)

        guard FileManager.default.createFile(atPath: tempURL.path, contents: nil) else {
            throw CocoaError(.fileWriteUnknown)
        }
        let fileHandle = try FileHandle(forWritingTo: tempURL)
        var committed = false
        var receivedSize: UInt64 = 0

        defer {
            try? fileHandle.close()
            if !committed {
                try? FileManager.default.removeItem(at: tempURL)
            }
        }

        while true {
            let msgData = try await receiveQUICMessageData(from: conn)
            let msg = try JSONDecoder().decode(QUICFileMessage.self, from: msgData)

            switch msg {
            case .chunk(let offset, let data):
                guard let nextSize = nextQUICReceivedSize(
                    offset: offset,
                    dataCount: data.count,
                    receivedSize: receivedSize,
                    fileSize: manifest.fileSize
                ) else { throw QUICTransferError.invalidChunk }
                try await performQUICFileIO {
                    try fileHandle.seek(toOffset: offset)
                    try fileHandle.write(contentsOf: data)
                }
                receivedSize = nextSize
            case .complete(let expectedSHA):
                try await performQUICFileIO {
                    try fileHandle.synchronize()
                }
                guard receivedSize == manifest.fileSize,
                      expectedSHA == manifest.sha256 else { throw QUICTransferError.invalidManifest }
                let actualSHA = try await sha256HexAsync(ofFileAt: tempURL)

                if actualSHA == expectedSHA {
                    try? FileManager.default.removeItem(at: finalURL)
                    try FileManager.default.moveItem(at: tempURL, to: finalURL)
                    committed = true
                    onFileReceived(manifest.transferID, finalURL)
                    print("[QUIC Receiver] File successfully received and verified: \(finalURL.path)")
                    try? await sendQUICMessage(.complete(sha256: actualSHA), over: conn)
                    return
                } else {
                    throw QUICTransferError.checksumMismatch
                }
            case .cancel:
                return
            default:
                break
            }
        }
    }

}
