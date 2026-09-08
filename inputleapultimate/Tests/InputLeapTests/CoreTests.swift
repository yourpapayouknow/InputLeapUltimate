import Testing
import Foundation
import Network
import Security
@testable import InputLeapCore
@testable import InputLeapPlatform
@testable import InputLeapProtocol

struct CoreTests {
    private final class ReceiveBox: @unchecked Sendable {
        var data: Data?
        var error: NWError?
        var isComplete = false
    }

    @Test func testKeepAliveMonitorFiresOnce() {
        let semaphore = DispatchSemaphore(value: 0)
        let monitor = KeepAliveMonitor(queue: DispatchQueue(label: "keepalive.test")) {
            semaphore.signal()
        }

        monitor.reset(after: 0.01)

        #expect(semaphore.wait(timeout: .now() + 1) == .success)
        #expect(semaphore.wait(timeout: .now() + 0.05) == .timedOut)
    }

    @Test func testControlParametersDisableNagle() throws {
        let parameters = try makeControlParameters(nil)
        let tcp = try #require(
            parameters.defaultProtocolStack.transportProtocol as? NWProtocolTCP.Options
        )

        #expect(tcp.noDelay)
    }

    @Test func testClientOptionsParsePairsAndRejectOddLists() {
        let options = ClientOptions(wireValues: [
            ClientOptions.heartbeat, 3_000,
            ClientOptions.clipboardSharing, 1,
            ClientOptions.clipboardSharingSize, 1_048_576,
        ])

        #expect(options?[ClientOptions.heartbeat] == 3_000)
        #expect(options?.heartbeatRate == 3.0)
        #expect(options?.clipboardSharingEnabled == true)
        #expect(options?.maximumClipboardSize == 1_048_576)
        #expect(ClientOptions(wireValues: [ClientOptions.heartbeat]) == nil)
    }

    @Test func testServerScreenLayoutFindsGridNeighbors() {
        let layout = ServerScreenLayout(
            localScreenName: "server",
            gridScreens: [
                [nil, nil, "up", nil, nil],
                [nil, "left", "server", "right", nil],
                [nil, nil, "down", nil, nil],
            ]
        )

        #expect(layout.neighbor(of: "SERVER", toward: .left) == "left")
        #expect(layout.neighbor(of: "server", toward: .right) == "right")
        #expect(layout.neighbor(of: "server", toward: .up) == "up")
        #expect(layout.neighbor(of: "server", toward: .down) == "down")
        #expect(layout.neighbor(of: "left", toward: .left) == nil)
    }

    @Test func testServerRoutesGridEdgeThroughEnterAndLeaveMessages() throws {
        let layout = ServerScreenLayout(
            localScreenName: "server",
            gridScreens: [["server", "client"]]
        )
        let server = ServerSession(screenLayout: layout)
        let connection = NWConnection(host: "127.0.0.1", port: 24_907, using: .tcp)
        let queue = DispatchQueue(label: "screen-switch.test")
        let ready = DispatchSemaphore(value: 0)
        let filter = PacketStreamFilter()

        try server.start(port: 24_907)
        defer {
            connection.cancel()
            server.stop()
        }
        connection.stateUpdateHandler = {
            if case .ready = $0 { ready.signal() }
        }
        connection.start(queue: queue)
        #expect(ready.wait(timeout: .now() + 1) == .success)

        #expect(try receiveMessage(from: connection, filter: filter) == .hello(major: 1, minor: 8))
        try send(.helloBack(major: 1, minor: 6, clientName: "client"), over: connection)
        #expect(try receiveMessage(from: connection, filter: filter) == .queryInfo)
        try send(.info(x: 0, y: 0, w: 100, h: 80, warp: 0, mx: 50, my: 40), over: connection)
        #expect(try receiveMessage(from: connection, filter: filter) == .infoAck)
        #expect(try receiveMessage(from: connection, filter: filter) == .setOptions(options: [ClientOptions.heartbeat, 1_000]))
        let clipboardPeer = try #require(server.clipboardPeer())
        #expect(clipboardPeer.protocolMinor == 6)
        #expect(!clipboardPeer.supportsFileClipboard)
        try server.sendClipboardSnapshot(
            ClipboardSnapshot(text: "source.txt"),
            to: clipboardPeer
        )
        guard case .clipboard(_, _, _, let clipboardData) =
            try receiveMessage(from: connection, filter: filter) else {
            Issue.record("Expected original-compatible DCLP fallback")
            return
        }
        #expect(ClipboardPayload.decodeText(clipboardData) == "source.txt")

        let captured = server.routeCapturedInput(.mouseMovedOnPrimary(
            x: 1919,
            y: 540,
            bounds: MacOSDisplayBounds(x: 0, y: 0, width: 1920, height: 1080),
            modifierMask: 0x0010
        ))
        #expect(captured)
        #expect(try receiveMessage(from: connection, filter: filter) == .enter(
            x: 0,
            y: 40,
            seqNum: 1,
            mask: 0x0010
        ))
        #expect(!server.routeCapturedInput(.mouseMovedOnPrimary(
            x: 1918,
            y: 540,
            bounds: MacOSDisplayBounds(x: 0, y: 0, width: 1920, height: 1080),
            modifierMask: 0x0010
        )))

        #expect(server.routeCapturedInput(.mouseMovedOnSecondary(
            deltaX: 10,
            deltaY: 0,
            modifierMask: 0x0010
        )))
        #expect(try receiveMessage(from: connection, filter: filter) == .mouseMove(x: 10, y: 40))

        #expect(server.routeCapturedInput(.mouseMovedOnSecondary(
            deltaX: 12,
            deltaY: 0,
            modifierMask: 0x0010
        )))
        #expect(try receiveMessage(from: connection, filter: filter) == .mouseMove(x: 22, y: 40))

        #expect(server.routeCapturedInput(.mouseMovedOnSecondary(
            deltaX: -23,
            deltaY: 0,
            modifierMask: 0x0010
        )))
        #expect(try receiveMessage(from: connection, filter: filter) == .leave)
        #expect(!server.routeCapturedInput(.mouseMovedOnSecondary(
            deltaX: 1,
            deltaY: 0,
            modifierMask: 0x0010
        )))
    }

    private func send(_ message: Message, over connection: NWConnection) throws {
        let completion = DispatchSemaphore(value: 0)
        let box = ReceiveBox()
        connection.send(content: message.encodeFramed(), completion: .contentProcessed {
            box.error = $0
            completion.signal()
        })
        guard completion.wait(timeout: .now() + 1) == .success else {
            throw NSError(domain: "CoreTests", code: 1)
        }
        if let error = box.error { throw error }
    }

    private func receiveMessage(from connection: NWConnection, filter: PacketStreamFilter) throws -> Message {
        while true {
            if let payload = try filter.popNextPacket() {
                return try Message.decode(payload: payload)
            }

            let completion = DispatchSemaphore(value: 0)
            let box = ReceiveBox()
            connection.receive(minimumIncompleteLength: 1, maximumLength: 4_096) { data, _, isComplete, error in
                box.data = data
                box.error = error
                box.isComplete = isComplete
                completion.signal()
            }
            guard completion.wait(timeout: .now() + 1) == .success else {
                throw NSError(domain: "CoreTests", code: 1)
            }
            if let error = box.error { throw error }
            guard let data = box.data, !data.isEmpty, !box.isComplete else {
                throw NSError(domain: "CoreTests", code: 1)
            }
            filter.append(data)
        }
    }

    @Test func testClientServerLoopbackHandshake() async throws {
        let server = ServerSession()
        let client = ClientSession(clientName: "loopback-mac")

        var serverReady = false
        var clientReady = false

        server.onStateChanged = { state in
            if case .ready = state {
                serverReady = true
            }
        }

        client.onStateChanged = { state in
            if case .ready = state {
                clientReady = true
            }
        }

        let testPort: UInt16 = 24899
        try server.start(port: testPort)

        // Give server time to bind
        try await Task.sleep(nanoseconds: 100_000_000)

        client.connect(host: "127.0.0.1", port: testPort)

        // Wait up to 3 seconds for handshake completion
        for _ in 0..<30 {
            if serverReady && clientReady {
                break
            }
            try await Task.sleep(nanoseconds: 100_000_000)
        }

        #expect(serverReady == true, "Server should reach ready state after handshake")
        #expect(clientReady == true, "Client should reach ready state after handshake")
        #expect(server.fileTransferPeerHost() == "127.0.0.1")

        client.disconnect()
        server.stop()
    }

    @Test func testClientServerRouteAtomicOfferAndDFCBControlForVersion18() async throws {
        let server = ServerSession()
        let client = ClientSession(
            clientName: "file-clipboard-client",
            accessibilityTrusted: { true }
        )
        let offer = try FileClipboardOffer(
            id: UUID(),
            items: [
                try FileClipboardItem(
                    id: UUID(),
                    name: "source.txt",
                    kind: .file,
                    size: 12
                ),
            ]
        )
        let (serverSnapshots, serverSnapshotContinuation) =
            AsyncStream<(ClipboardSnapshot, ServerClipboardPeer)>.makeStream()
        let (clientSnapshots, clientSnapshotContinuation) =
            AsyncStream<ClipboardSnapshot>.makeStream()
        let (clientFileMessages, clientFileContinuation) =
            AsyncStream<FileClipboardMessage>.makeStream()
        let (peerDisconnects, peerDisconnectContinuation) =
            AsyncStream<ServerClipboardPeer>.makeStream()
        let (serverImages, serverImageContinuation) =
            AsyncStream<ClipboardSnapshot>.makeStream()
        var serverSnapshotIterator = serverSnapshots.makeAsyncIterator()
        var clientSnapshotIterator = clientSnapshots.makeAsyncIterator()
        var clientFileIterator = clientFileMessages.makeAsyncIterator()
        var peerDisconnectIterator = peerDisconnects.makeAsyncIterator()
        server.onClipboardSnapshot = {
            if $0.image != nil { serverImageContinuation.yield($0) }
            serverSnapshotContinuation.yield(($0, $1))
        }
        client.onClipboardSnapshot = {
            clientSnapshotContinuation.yield($0)
        }
        client.onFileClipboardMessage = {
            clientFileContinuation.yield($0)
        }
        server.onClipboardPeerDisconnected = {
            peerDisconnectContinuation.yield($0)
        }

        let port: UInt16 = 24_910
        try server.start(port: port)
        defer {
            client.disconnect()
            server.stop()
        }
        try await Task.sleep(for: .milliseconds(100))
        client.connect(host: "127.0.0.1", port: port)

        for _ in 0..<30 where !client.supportsFileClipboard() {
            try await Task.sleep(for: .milliseconds(50))
        }
        #expect(client.supportsFileClipboard())
        let peer = try #require(server.clipboardPeer())

        let snapshot = ClipboardSnapshot(text: "source.txt", fileOffer: offer)
        try client.sendClipboardSnapshot(snapshot)
        let serverSnapshot = await serverSnapshotIterator.next()
        #expect(serverSnapshot?.0 == snapshot)
        #expect(serverSnapshot?.1 == peer)

        let imageSnapshot = ClipboardSnapshot(image: .png(Data([137, 80, 78, 71])))
        try client.sendClipboardSnapshot(imageSnapshot)
        let receivedImageSnapshot = await withTaskGroup(of: ClipboardSnapshot?.self) { group in
            group.addTask {
                var iterator = serverImages.makeAsyncIterator()
                return await iterator.next()
            }
            group.addTask {
                try? await Task.sleep(for: .seconds(1))
                return nil
            }
            let first = await group.next()!
            group.cancelAll()
            return first
        }
        #expect(receivedImageSnapshot == imageSnapshot)

        try server.sendClipboardSnapshot(snapshot, to: peer)
        #expect(await clientSnapshotIterator.next() == snapshot)

        let request = FileClipboardMessage.request(
            try FileClipboardRequest(
                offerID: offer.id,
                itemIDs: [offer.items[0].id]
            )
        )
        try server.sendFileClipboard(request, to: peer)
        #expect(await clientFileIterator.next() == request)

        let cancel = FileClipboardMessage.cancel(
            try FileClipboardRequest(
                offerID: offer.id,
                itemIDs: [offer.items[0].id]
            )
        )
        try server.sendFileClipboard(cancel, to: peer)
        #expect(await clientFileIterator.next() == cancel)

        client.disconnect()
        #expect(await peerDisconnectIterator.next() == peer)
    }

    @Test func testServerKeepsTwoClientConnections() async throws {
        let server = ServerSession()
        let first = ClientSession(clientName: "first")
        let second = ClientSession(clientName: "second")
        var firstReady = false
        var secondReady = false

        first.onStateChanged = { if case .ready = $0 { firstReady = true } }
        second.onStateChanged = { if case .ready = $0 { secondReady = true } }

        let port: UInt16 = 24900
        try server.start(port: port)
        try await Task.sleep(nanoseconds: 100_000_000)
        first.connect(host: "127.0.0.1", port: port)
        second.connect(host: "127.0.0.1", port: port)

        for _ in 0..<30 where !firstReady || !secondReady {
            try await Task.sleep(nanoseconds: 100_000_000)
        }

        #expect(firstReady)
        #expect(secondReady)
        first.disconnect()
        second.disconnect()
        server.stop()
    }

    @Test func testServerRemovesSilentHeartbeatClient() throws {
        // Verify that an established client that stops answering is removed.
        let server = ServerSession(heartbeatRate: 0.05)
        let connection = NWConnection(host: "127.0.0.1", port: 24_908, using: .tcp)
        let queue = DispatchQueue(label: "silent-heartbeat.test")
        let ready = DispatchSemaphore(value: 0)
        let filter = PacketStreamFilter()

        try server.start(port: 24_908)
        defer {
            connection.cancel()
            server.stop()
        }
        connection.stateUpdateHandler = {
            if case .ready = $0 { ready.signal() }
        }
        connection.start(queue: queue)
        #expect(ready.wait(timeout: .now() + 1) == .success)

        #expect(try receiveMessage(from: connection, filter: filter) == .hello(major: 1, minor: 8))
        try send(.helloBack(major: 1, minor: 8, clientName: "silent"), over: connection)
        #expect(try receiveMessage(from: connection, filter: filter) == .queryInfo)
        try send(.info(x: 0, y: 0, w: 100, h: 80, warp: 0, mx: 50, my: 40), over: connection)
        #expect(try receiveMessage(from: connection, filter: filter) == .infoAck)
        #expect(try receiveMessage(from: connection, filter: filter) == .setOptions(options: [ClientOptions.heartbeat, 50]))
        #expect(server.clipboardPeer() != nil)

        Thread.sleep(forTimeInterval: 0.25)
        #expect(server.clipboardPeer() == nil)
    }

    @Test func testServerDisconnectsMalformedPacketStream() throws {
        let server = ServerSession()
        let connection = NWConnection(host: "127.0.0.1", port: 24_905, using: .tcp)
        let queue = DispatchQueue(label: "malformed-packet.test")
        let ready = DispatchSemaphore(value: 0)
        let greeting = DispatchSemaphore(value: 0)
        let disconnected = DispatchSemaphore(value: 0)

        try server.start(port: 24_905)
        defer {
            connection.cancel()
            server.stop()
        }

        connection.stateUpdateHandler = {
            if case .ready = $0 { ready.signal() }
        }
        connection.start(queue: queue)
        #expect(ready.wait(timeout: .now() + 1) == .success)

        connection.receive(minimumIncompleteLength: 1, maximumLength: 4_096) { _, _, _, _ in
            greeting.signal()
        }
        #expect(greeting.wait(timeout: .now() + 1) == .success)

        connection.send(content: Data([0xff, 0xff, 0xff, 0xff]), completion: .contentProcessed { _ in })
        connection.receive(minimumIncompleteLength: 1, maximumLength: 1) { _, _, isComplete, error in
            if isComplete || error != nil {
                disconnected.signal()
            }
        }

        #expect(disconnected.wait(timeout: .now() + 1) == .success)
    }

    @Test func testClientDisconnectsMalformedPacketStream() throws {
        let listener = try NWListener(using: .tcp, on: 24_906)
        let client = ClientSession(
            clientName: "malformed-packet-client",
            reconnectDelay: 10,
            accessibilityTrusted: { true }
        )
        let queue = DispatchQueue(label: "malformed-packet-server.test")
        let listenerReady = DispatchSemaphore(value: 0)
        let disconnected = DispatchSemaphore(value: 0)
        var reachedHandshake = false

        listener.stateUpdateHandler = {
            if case .ready = $0 { listenerReady.signal() }
        }
        listener.newConnectionHandler = { connection in
            connection.stateUpdateHandler = { state in
                if case .ready = state {
                    connection.send(
                        content: Data([0xff, 0xff, 0xff, 0xff]),
                        completion: .contentProcessed { _ in }
                    )
                }
            }
            connection.start(queue: queue)
        }
        client.onStateChanged = { state in
            if case .handshaking = state {
                reachedHandshake = true
            } else if case .connecting = state, reachedHandshake {
                disconnected.signal()
            }
        }

        listener.start(queue: queue)
        defer {
            client.disconnect()
            listener.cancel()
        }
        #expect(listenerReady.wait(timeout: .now() + 1) == .success)
        client.connect(host: "127.0.0.1", port: 24_906)

        #expect(disconnected.wait(timeout: .now() + 1) == .success)
    }

    @Test func testClientStopsWhenAccessibilityIsRevoked() async throws {
        let server = ServerSession()
        let client = ClientSession(
            clientName: "permission-test",
            accessibilityCheckInterval: 0.01,
            accessibilityTrusted: { false }
        )
        var permissionFailure = false
        client.onStateChanged = {
            if case .failed(let message) = $0, message.contains("Accessibility") {
                permissionFailure = true
            }
        }

        let port: UInt16 = 24901
        try server.start(port: port)
        try await Task.sleep(nanoseconds: 100_000_000)
        client.connect(host: "127.0.0.1", port: port)

        for _ in 0..<30 where !permissionFailure {
            try await Task.sleep(nanoseconds: 20_000_000)
        }

        #expect(permissionFailure)
        client.disconnect()
        server.stop()
    }

    @Test func testInputLeapFingerprintDatabaseParsing() throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let hex = String(repeating: "ab", count: 32)
        try "v2:sha1:0011\nv2:sha256:\(hex)\ninvalid\n".write(
            to: url,
            atomically: true,
            encoding: .utf8
        )
        defer { try? FileManager.default.removeItem(at: url) }

        let fingerprints = try readInputLeapSHA256Fingerprints(at: url)
        #expect(fingerprints == [Data(repeating: 0xab, count: 32)])
        #expect(formatInputLeapFingerprint(fingerprints[0]).hasPrefix("AB:AB:AB"))

        let trusted = Data(repeating: 0xcd, count: 32)
        try trustInputLeapSHA256Fingerprint(trusted, at: url)
        try trustInputLeapSHA256Fingerprint(trusted, at: url)
        #expect(try readInputLeapSHA256Fingerprints(at: url) == [fingerprints[0], trusted])
    }

    @Test func testControlTLSIdentityUnlocksPrivateKeyAfterKeychainRelocks() throws {
        let pemURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL/InputLeap.pem")
        guard FileManager.default.fileExists(atPath: pemURL.path) else { return }

        let identity = try ControlTLSIdentity(pemURL: pemURL)
        let keychainValue = try #require(
            Mirror(reflecting: identity).children
                .first(where: { $0.label == "keychain" })?.value
        )
        let keychain = keychainValue as! SecKeychain
        typealias Lock = @convention(c) (SecKeychain?) -> OSStatus
        let security = dlopen(
            "/System/Library/Frameworks/Security.framework/Security",
            RTLD_LAZY
        )!
        let lock = unsafeBitCast(
            dlsym(security, "SecKeychainLock"),
            to: Lock.self
        )

        #expect(lock(keychain) == errSecSuccess)
        try identity.unlockForTLS()

        var privateKey: SecKey?
        #expect(SecIdentityCopyPrivateKey(identity.identity, &privateKey) == errSecSuccess)
        let key = try #require(privateKey)
        var error: Unmanaged<CFError>?
        let signature = SecKeyCreateSignature(
            key,
            .rsaSignatureMessagePKCS1v15SHA256,
            Data("InputLeap TLS unlock probe".utf8) as CFData,
            &error
        )
        #expect(signature != nil)
        #expect(error == nil)
    }

    @Test func testControlTLSLoopbackWithOriginalIdentity() async throws {
        let pemURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL/InputLeap.pem")
        guard FileManager.default.fileExists(atPath: pemURL.path) else { return }

        let identity = try ControlTLSIdentity(pemURL: pemURL)
        let serverTLS = try ControlTLSConfiguration(
            identity: identity,
            trustedPeerCertificateSHA256: [],
            requiresPeerAuthentication: false
        )
        let clientTLS = try ControlTLSConfiguration(
            identity: identity,
            trustedPeerCertificateSHA256: [identity.certificateSHA256],
            requiresPeerAuthentication: true
        )
        let server = ServerSession(tlsConfiguration: serverTLS)
        let client = ClientSession(
            clientName: "tls-loopback",
            accessibilityTrusted: { true },
            tlsConfiguration: clientTLS
        )
        var serverReady = false
        var clientReady = false
        server.onStateChanged = { if case .ready = $0 { serverReady = true } }
        client.onStateChanged = { if case .ready = $0 { clientReady = true } }

        let port: UInt16 = 24902
        try server.start(port: port)
        defer {
            client.disconnect()
            server.stop()
        }
        try await Task.sleep(nanoseconds: 100_000_000)
        client.connect(host: "127.0.0.1", port: port)

        for _ in 0..<30 where !serverReady || !clientReady {
            try await Task.sleep(nanoseconds: 100_000_000)
        }

        #expect(server.usesTLS)
        #expect(client.usesTLS)
        #expect(serverReady)
        #expect(clientReady)
    }

    @Test func testControlTLSCanTrustFirstPeer() async throws {
        let pemURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL/InputLeap.pem")
        guard FileManager.default.fileExists(atPath: pemURL.path) else { return }

        let identity = try ControlTLSIdentity(pemURL: pemURL)
        let serverTLS = try ControlTLSConfiguration(
            identity: identity,
            trustedPeerCertificateSHA256: [],
            requiresPeerAuthentication: false
        )
        let clientTLS = try ControlTLSConfiguration(
            identity: identity,
            trustedPeerCertificateSHA256: [],
            requiresPeerAuthentication: true,
            trustUnrecognizedPeer: { $0 == identity.certificateSHA256 }
        )
        let server = ServerSession(tlsConfiguration: serverTLS)
        let client = ClientSession(
            clientName: "tls-first-trust",
            accessibilityTrusted: { true },
            tlsConfiguration: clientTLS
        )
        var clientReady = false
        client.onStateChanged = { if case .ready = $0 { clientReady = true } }

        let port: UInt16 = 24_904
        try server.start(port: port)
        defer {
            client.disconnect()
            server.stop()
        }
        try await Task.sleep(nanoseconds: 100_000_000)
        client.connect(host: "127.0.0.1", port: port)
        for _ in 0..<30 where !clientReady {
            try await Task.sleep(nanoseconds: 100_000_000)
        }

        #expect(clientReady)
    }
}
