import Testing
import Foundation
import CryptoKit
import Network
@testable import InputLeapCore

struct QUICTests {
    @Test func testFileMessageEncodingDecoding() throws {
        let transferID = UUID()
        let manifest = FileManifest(
            fileName: "test.txt",
            relativePath: "test.txt",
            fileSize: 1024,
            sha256: "abcd1234ef",
            transferID: transferID
        )
        let offerMsg = QUICFileMessage.offer(manifest: [manifest])

        let encoder = JSONEncoder()
        let decoder = JSONDecoder()

        let data = try encoder.encode(offerMsg)
        let decodedMsg = try decoder.decode(QUICFileMessage.self, from: data)

        #expect(decodedMsg == offerMsg)

        let legacyData = Data(
            #"{"fileName":"test.txt","fileSize":1024,"relativePath":"test.txt","sha256":"abcd1234ef"}"#.utf8
        )
        #expect(try decoder.decode(FileManifest.self, from: legacyData).transferID == nil)
        let manualManifest = FileManifest(
            fileName: "test.txt",
            relativePath: "test.txt",
            fileSize: 1024,
            sha256: "abcd1234ef"
        )
        #expect(!String(decoding: try encoder.encode(manualManifest), as: UTF8.self).contains("transferID"))
    }

    @Test func testSHA256Integrity() {
        let sampleData = Data("InputLeap QUIC File Transfer Payload".utf8)
        let digest = SHA256.hash(data: sampleData)
        let shaStr = digest.map { String(format: "%02x", $0) }.joined()

        #expect(shaStr.count == 64)
    }

    @Test func testFileSHA256UsesIncrementalReads() async throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let data = Data((0..<1024).map { UInt8($0 % 251) })
        try data.write(to: url)
        defer { try? FileManager.default.removeItem(at: url) }

        let expected = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        #expect(try await sha256HexAsync(ofFileAt: url, chunkSize: 17) == expected)
    }

    @Test func testFileSHA256StopsWhenCancelled() async throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        #expect(FileManager.default.createFile(atPath: url.path, contents: nil))
        let handle = try FileHandle(forWritingTo: url)
        try handle.truncate(atOffset: 128 * 1024 * 1024)
        try handle.close()
        defer { try? FileManager.default.removeItem(at: url) }

        let hash = Task {
            try await sha256HexAsync(ofFileAt: url)
        }
        hash.cancel()

        do {
            _ = try await hash.value
            Issue.record("Cancelled hashing completed instead of throwing CancellationError")
        } catch is CancellationError {
            // Expected.
        }
    }

    @Test @MainActor func testFileSHA256LeavesMainActorResponsive() async throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        #expect(FileManager.default.createFile(atPath: url.path, contents: nil))
        let handle = try FileHandle(forWritingTo: url)
        try handle.truncate(atOffset: 128 * 1024 * 1024)
        try handle.close()
        defer { try? FileManager.default.removeItem(at: url) }

        let start = ContinuousClock.now
        let hash = Task {
            try await sha256HexAsync(ofFileAt: url)
        }
        await Task.yield()
        #expect(start.duration(to: .now) < .milliseconds(200))
        hash.cancel()
        _ = try? await hash.value
    }

    @Test func testPathSanitization() {
        let unsafePaths = ["../etc/passwd", "../../secret.txt", "/abs/path/file.txt", "normal.png"]
        let safeResults = unsafePaths.map { ($0 as NSString).lastPathComponent }

        #expect(safeResults[0] == "passwd")
        #expect(safeResults[1] == "secret.txt")
        #expect(safeResults[2] == "file.txt")
        #expect(safeResults[3] == "normal.png")
    }

    @Test func testLazyTransfersUsePerTransferCacheDirectories() {
        let base = URL(fileURLWithPath: "/tmp/received", isDirectory: true)
        let cache = URL(fileURLWithPath: "/tmp/cache", isDirectory: true)
        let transferID = UUID(uuidString: "01234567-89AB-CDEF-0123-456789ABCDEF")!

        #expect(quicTransferDestinationDirectory(base: base, transferID: nil) == base)
        #expect(
            quicTransferDestinationDirectory(base: base, transferID: transferID)
                == base
                    .appendingPathComponent(".inputleap-cache", isDirectory: true)
                    .appendingPathComponent(transferID.uuidString, isDirectory: true)
        )
        #expect(
            quicTransferDestinationDirectory(
                base: base,
                transferID: transferID,
                delayedCacheDirectory: cache
            ) == cache.appendingPathComponent(transferID.uuidString, isDirectory: true)
        )
    }

    @Test func testQUICTransferBounds() throws {
        #expect(try validatedQUICMessageLength(Data([0, 0, 0, 16])) == 16)
        #expect(throws: QUICTransferError.self) {
            try validatedQUICMessageLength(Data([0, 16, 0, 1]), maximum: 1024)
        }

        #expect(nextQUICReceivedSize(offset: 0, dataCount: 64, receivedSize: 0, fileSize: 64) == 64)
        #expect(nextQUICReceivedSize(offset: 1, dataCount: 64, receivedSize: 0, fileSize: 64) == nil)
        #expect(nextQUICReceivedSize(offset: 0, dataCount: quicChunkSize + 1, receivedSize: 0, fileSize: .max) == nil)
        #expect(nextQUICReceivedSize(offset: 0, dataCount: 65, receivedSize: 0, fileSize: 64) == nil)
    }

    @Test func testFileChunkIOBoundaries() async throws {
        for size in [0, 1, quicChunkSize, quicChunkSize + 1] {
            let source = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
            let destination = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
            let expected = Data((0..<size).map { UInt8($0 % 251) })
            try expected.write(to: source)
            #expect(FileManager.default.createFile(atPath: destination.path, contents: nil))
            defer {
                try? FileManager.default.removeItem(at: source)
                try? FileManager.default.removeItem(at: destination)
            }

            let reader = try FileHandle(forReadingFrom: source)
            let writer = try FileHandle(forWritingTo: destination)
            var offset: UInt64 = 0
            while true {
                let data = try await performQUICFileIO {
                    try reader.read(upToCount: quicChunkSize)
                }
                guard let data, !data.isEmpty else { break }
                let chunkOffset = offset
                try await performQUICFileIO {
                    try writer.seek(toOffset: chunkOffset)
                    try writer.write(contentsOf: data)
                }
                offset += UInt64(data.count)
            }
            try reader.close()
            try writer.close()

            #expect(offset == UInt64(size))
            #expect(try Data(contentsOf: destination) == expected)
        }
    }

    @Test func testFileIOCancellationStopsAfterCurrentOperation() async throws {
        let (started, startedContinuation) = AsyncStream<Void>.makeStream()
        var startedIterator = started.makeAsyncIterator()
        let release = DispatchSemaphore(value: 0)
        let operation = Task {
            try await performQUICFileIO {
                startedContinuation.yield()
                release.wait()
                return true
            }
        }

        _ = await startedIterator.next()
        operation.cancel()
        release.signal()
        do {
            _ = try await operation.value
            Issue.record("Cancelled file IO completed without CancellationError")
        } catch is CancellationError {
            // Expected after the bounded blocking operation returns.
        }
    }

    @Test func testQUICRequiresCertificateFingerprint() throws {
        #expect(throws: QUICTransferError.self) {
            try validatedQUICCertificateFingerprint(Data(repeating: 0, count: 31))
        }
        #expect(try validatedQUICCertificateFingerprint(Data(repeating: 0, count: 32)).count == 32)
        #expect(throws: QUICTransferError.self) {
            try validatedQUICCertificateFingerprints([])
        }
        #expect(try validatedQUICCertificateFingerprints([Data(repeating: 0, count: 32)]).count == 1)
        #expect(constantTimeEqual(Data([1, 2, 3]), Data([1, 2, 3])))
        #expect(!constantTimeEqual(Data([1, 2, 3]), Data([1, 2, 4])))
    }

    @Test func testQUICUsesFiniteIdleTimeout() {
        let options = makeFileTransferQUICOptions()

        #expect(options.idleTimeout == 30_000)
        #expect(options.direction == .bidirectional)
        #expect(!options.isDatagram)
    }

    @Test func testFileTransferPacingDelay() {
        #expect(
            quicFileTransferPacingDelayNanoseconds(
                sentBytes: quicFileTransferMaximumBytesPerSecond,
                elapsedNanoseconds: 900_000_000
            ) == 100_000_000
        )
        #expect(
            quicFileTransferPacingDelayNanoseconds(
                sentBytes: quicFileTransferMaximumBytesPerSecond,
                elapsedNanoseconds: 1_000_000_000
            ) == 0
        )
    }

    @Test func testQUICFileTransferLoopback() async throws {
        let pemURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL/InputLeap.pem")
        guard FileManager.default.fileExists(atPath: pemURL.path) else { return }

        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let received = root.appendingPathComponent("received")
        let source = root.appendingPathComponent("sample.txt")
        try FileManager.default.createDirectory(at: received, withIntermediateDirectories: true)
        try Data("InputLeap file transfer".utf8).write(to: source)
        defer { try? FileManager.default.removeItem(at: root) }

        let identity = try ControlTLSIdentity(pemURL: pemURL)
        let (completionStream, completionContinuation) =
            AsyncStream<(UUID?, URL)>.makeStream()
        var completionIterator = completionStream.makeAsyncIterator()
        let receiver = try QUICFileTransferReceiver(
            destinationDirectory: received,
            identity: identity,
            trustedPeerCertificateSHA256: [identity.certificateSHA256],
            onFileReceived: { transferID, url in
                completionContinuation.yield((transferID, url))
            }
        )
        try receiver.start(port: 24_907)
        defer { receiver.stop() }
        try await Task.sleep(for: .milliseconds(100))

        let sender = try QUICFileTransferSender(
            identity: identity,
            trustedPeerCertificateSHA256: [identity.certificateSHA256]
        )
        let transferID = UUID()
        try await sender.sendFile(
            at: source,
            host: "127.0.0.1",
            port: 24_907,
            transferID: transferID
        )

        let destination = quicTransferDestinationDirectory(
            base: received,
            transferID: transferID
        ).appendingPathComponent(source.lastPathComponent)
        let completion = await completionIterator.next()
        #expect(completion?.0 == transferID)
        #expect(completion?.1 == destination)
        for _ in 0..<20 where !FileManager.default.fileExists(atPath: destination.path) {
            try await Task.sleep(for: .milliseconds(50))
        }
        #expect(try Data(contentsOf: destination) == Data(contentsOf: source))
    }

    // Verifies Network.framework interoperability against an explicitly configured peer.
    @Test func testConfiguredQUICPeerInterop() async throws {
        let environment = ProcessInfo.processInfo.environment
        guard let host = environment["INPUTLEAP_QUIC_HOST"],
              let trustedPath = environment["INPUTLEAP_QUIC_TRUSTED"] else {
            return
        }

        let pemURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL/InputLeap.pem")
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let source = root.appendingPathComponent("interop-probe.txt")
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        try Data("InputLeap QUIC interoperability".utf8).write(to: source)
        defer { try? FileManager.default.removeItem(at: root) }

        let identity = try ControlTLSIdentity(pemURL: pemURL)
        let trusted = try readInputLeapSHA256Fingerprints(at: URL(fileURLWithPath: trustedPath))
        let sender = try QUICFileTransferSender(
            identity: identity,
            trustedPeerCertificateSHA256: trusted
        )
        try await sender.sendFile(
            at: source,
            host: host,
            transferID: UUID()
        )
    }

    @Test func testStoppingReceiverCancelsTransferAndRemovesTemporaryFile() async throws {
        let pemURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL/InputLeap.pem")
        guard FileManager.default.fileExists(atPath: pemURL.path) else { return }

        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let received = root.appendingPathComponent("received")
        let source = root.appendingPathComponent("large.bin")
        try FileManager.default.createDirectory(at: received, withIntermediateDirectories: true)
        #expect(FileManager.default.createFile(atPath: source.path, contents: nil))
        let sourceHandle = try FileHandle(forWritingTo: source)
        try sourceHandle.truncate(atOffset: 128 * 1024 * 1024)
        try sourceHandle.close()
        defer { try? FileManager.default.removeItem(at: root) }

        let identity = try ControlTLSIdentity(pemURL: pemURL)
        let receiver = try QUICFileTransferReceiver(
            destinationDirectory: received,
            identity: identity,
            trustedPeerCertificateSHA256: [identity.certificateSHA256]
        )
        try receiver.start(port: 24_911)
        defer { receiver.stop() }
        try await Task.sleep(for: .milliseconds(100))

        let sender = try QUICFileTransferSender(
            identity: identity,
            trustedPeerCertificateSHA256: [identity.certificateSHA256]
        )
        let transferID = UUID()
        let transfer = Task {
            try await sender.sendFile(
                at: source,
                host: "127.0.0.1",
                port: 24_911,
                transferID: transferID
            )
        }
        let transferDirectory = quicTransferDestinationDirectory(
            base: received,
            transferID: transferID
        )
        var temporaryFileAppeared = false
        for _ in 0..<200 {
            let names = (try? FileManager.default.contentsOfDirectory(atPath: transferDirectory.path)) ?? []
            if names.contains(where: { $0.hasPrefix(".inputleap_tmp_") }) {
                temporaryFileAppeared = true
                break
            }
            try await Task.sleep(for: .milliseconds(10))
        }
        #expect(temporaryFileAppeared)

        receiver.stop()
        transfer.cancel()
        _ = try? await transfer.value
        for _ in 0..<100 {
            let names = (try? FileManager.default.contentsOfDirectory(atPath: transferDirectory.path)) ?? []
            if !names.contains(where: { $0.hasPrefix(".inputleap_tmp_") }) {
                break
            }
            try await Task.sleep(for: .milliseconds(10))
        }
        let remainingNames =
            (try? FileManager.default.contentsOfDirectory(atPath: transferDirectory.path)) ?? []
        #expect(!remainingNames.contains(where: { $0.hasPrefix(".inputleap_tmp_") }))
    }
}
