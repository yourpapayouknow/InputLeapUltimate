import Foundation
import Testing
@testable import InputLeapApp

struct AppModelTests {
    @Test @MainActor func testMainWindowSettingsPersist() {
        let suite = "InputLeapAppTests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }

        let model = AppModel(defaults: defaults)
        #expect(model.role == .client)

        model.role = .server
        model.serverConfigType = .externalConfig
        model.serverIP = "10.1.1.2"
        model.autoConfig = true
        model.persistMainSettings()

        let restored = AppModel(defaults: defaults)
        #expect(restored.role == .server)
        #expect(restored.serverConfigType == .externalConfig)
        #expect(restored.serverIP == "10.1.1.2")
        #expect(restored.autoConfig)
    }

    @Test @MainActor func testClientWithoutServerIPStaysStopped() {
        let suite = "InputLeapAppTests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }

        let model = AppModel(defaults: defaults)
        model.role = .client
        model.serverIP = ""
        model.start()

        #expect(model.runState == .stopped)
        #expect(model.statusText == "InputLeap is not running.")
        #expect(model.alertMessage == "Enter the server IP before starting InputLeap.")
    }

    @Test @MainActor func testStartRequiresAccessibilityPermission() {
        let suite = "InputLeapAppTests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }

        let model = AppModel(defaults: defaults, accessibilityTrusted: { false })
        model.serverIP = "127.0.0.1"
        model.start()

        #expect(model.runState == .stopped)
        #expect(model.alertMessage?.contains("Accessibility") == true)
    }

    @Test @MainActor func testUnavailableTLSFailsClosed() {
        let suite = "InputLeapAppTests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        let missingSSLDirectory = FileManager.default.temporaryDirectory
            .appendingPathComponent(UUID().uuidString)

        let model = AppModel(
            defaults: defaults,
            accessibilityTrusted: { true },
            sslDirectory: missingSSLDirectory
        )
        model.role = .server
        model.settings.enableTLS = true
        model.settings.port = 0
        defer { if model.isActive { model.stop() } }

        model.start()

        #expect(model.runState == .stopped)
        #expect(model.alertMessage?.contains("certificate") == true)
        #expect(!model.controlChannelEncrypted)
    }

    @Test @MainActor func testAvailableTLSReportsEncryptedTransport() async throws {
        let sslDirectory = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL")
        guard FileManager.default.fileExists(
            atPath: sslDirectory.appendingPathComponent("InputLeap.pem").path
        ) else { return }

        let suite = "InputLeapAppTests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        let model = AppModel(
            defaults: defaults,
            accessibilityTrusted: { true },
            sslDirectory: sslDirectory
        )
        model.role = .server
        model.settings.enableTLS = true
        model.settings.requireClientCertificate = false
        model.settings.port = 24_903
        defer { if model.isActive { model.stop() } }

        model.start()
        for _ in 0..<20 where model.runState != .running {
            try await Task.sleep(nanoseconds: 50_000_000)
        }

        #expect(model.runState == .running)
        #expect(model.controlChannelEncrypted)
        #expect(!model.sslFingerprint.isEmpty)
    }

    @Test func testMovingScreenOntoOccupiedCellSwapsScreens() {
        var configuration = ServerConfiguration.initial(screenName: "server")
        configuration.gridScreens[1][3] = "client"

        configuration.moveScreen(named: "server", toRow: 1, column: 3)

        #expect(configuration.gridScreens[1][2] == "client")
        #expect(configuration.gridScreens[1][3] == "server")
    }
}
