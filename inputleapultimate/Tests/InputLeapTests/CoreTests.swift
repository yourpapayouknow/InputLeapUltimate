import Testing
import Foundation
@testable import InputLeapCore
@testable import InputLeapProtocol

struct CoreTests {
    @Test func testKeepAliveMonitorFiresOnce() {
        let semaphore = DispatchSemaphore(value: 0)
        let monitor = KeepAliveMonitor(queue: DispatchQueue(label: "keepalive.test")) {
            semaphore.signal()
        }

        monitor.reset(after: 0.01)

        #expect(semaphore.wait(timeout: .now() + 1) == .success)
        #expect(semaphore.wait(timeout: .now() + 0.05) == .timedOut)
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

        client.disconnect()
        server.stop()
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
}
