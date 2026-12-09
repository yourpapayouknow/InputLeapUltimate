import AppKit
import Foundation
import Testing
@testable import InputLeapApp
@testable import InputLeapCore

struct AppModelTests {
    @Test func testTrayIconResourcesArePackaged() {
        #expect(AppResources.bundle.url(forResource: "TrayIcon", withExtension: "png") != nil)
        #expect(AppResources.bundle.url(forResource: "MingCute-LICENSE", withExtension: "txt") != nil)
    }

    @Test @MainActor func testTrayIconIsTransparentTemplateMask() throws {
        let url = try #require(AppResources.bundle.url(forResource: "TrayIcon", withExtension: "png"))
        let data = try Data(contentsOf: url)
        let bitmap = try #require(NSBitmapImageRep(data: data))
        var hasTransparent = false
        var hasOpaque = false
        for x in stride(from: 0, to: bitmap.pixelsWide, by: 4) {
            for y in stride(from: 0, to: bitmap.pixelsHigh, by: 4) {
                guard let alpha = bitmap.colorAt(x: x, y: y)?.alphaComponent else { continue }
                if alpha < 0.05 { hasTransparent = true }
                if alpha > 0.95 { hasOpaque = true }
            }
        }
        #expect(hasTransparent && hasOpaque)
    }

    @Test func testSimplifiedChineseLocalization() {
        #expect(AppLocalization.locale(for: "简体中文").identifier == "zh-Hans")
        #expect(AppLocalization.text("General", language: "简体中文") == "通用")
    }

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

    @Test @MainActor func testFileTransferSettingsPersist() {
        let suite = "InputLeapAppTests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        let destination = FileManager.default.temporaryDirectory
            .appendingPathComponent(UUID().uuidString).path

        let model = AppModel(defaults: defaults, accessibilityTrusted: { true }, serverInputCapture: nil)
        model.applyFileTransferSettings(enabled: false, destination: destination)

        let reloaded = AppModel(defaults: defaults, accessibilityTrusted: { true }, serverInputCapture: nil)
        #expect(!reloaded.fileTransferEnabled)
        #expect(reloaded.fileTransferDestination == destination)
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

    @Test @MainActor func testUnavailableTLSFailsClosed() async throws {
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
        for _ in 0..<20 where model.alertMessage == nil {
            try await Task.sleep(nanoseconds: 25_000_000)
        }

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
            sslDirectory: sslDirectory,
            serverInputCapture: nil
        )
        model.role = .server
        model.settings.enableTLS = true
        model.settings.requireClientCertificate = false
        model.settings.port = 24_903
        defer { if model.isActive { model.stop() } }

        // 验证证书导入不会阻塞按钮动作所在的主线程。
        let elapsed = ContinuousClock().measure {
            model.start()
        }
        #expect(elapsed < .milliseconds(100))
        for _ in 0..<20 where model.runState != .running {
            try await Task.sleep(nanoseconds: 50_000_000)
        }

        #expect(model.runState == .running)
        #expect(model.controlChannelEncrypted)
        #expect(!model.sslFingerprint.isEmpty)
    }

    @Test @MainActor func testTLSFirstPeerTrustIsPersisted() async throws {
        let originalPEM = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL/InputLeap.pem")
        guard FileManager.default.fileExists(atPath: originalPEM.path) else { return }

        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let sslDirectory = root.appendingPathComponent("SSL")
        try FileManager.default.createDirectory(at: sslDirectory, withIntermediateDirectories: true)
        try FileManager.default.copyItem(
            at: originalPEM,
            to: sslDirectory.appendingPathComponent("InputLeap.pem")
        )
        defer { try? FileManager.default.removeItem(at: root) }

        let identity = try ControlTLSIdentity(pemURL: originalPEM)
        let serverTLS = try ControlTLSConfiguration(
            identity: identity,
            trustedPeerCertificateSHA256: [],
            requiresPeerAuthentication: false
        )
        let server = ServerSession(tlsConfiguration: serverTLS)
        try server.start(port: 24_905)
        defer { server.stop() }
        try await Task.sleep(nanoseconds: 100_000_000)

        let suite = "InputLeapAppTests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        let model = AppModel(
            defaults: defaults,
            accessibilityTrusted: { true },
            sslDirectory: sslDirectory,
            confirmPeerTrust: { _ in true }
        )
        model.role = .client
        model.serverIP = "127.0.0.1"
        model.settings.enableTLS = true
        model.settings.port = 24_905
        defer { if model.isActive { model.stop() } }

        model.start()
        for _ in 0..<30 where model.runState != .running {
            try await Task.sleep(nanoseconds: 100_000_000)
        }

        let trustedURL = sslDirectory.appendingPathComponent("Fingerprints/TrustedServers.txt")
        #expect(model.runState == .running)
        #expect(model.controlChannelEncrypted)
        #expect(try readInputLeapSHA256Fingerprints(at: trustedURL) == [identity.certificateSHA256])
    }

    @Test func testMovingScreenOntoOccupiedCellSwapsScreens() {
        var configuration = ServerConfiguration.initial(screenName: "server")
        configuration.gridScreens[1][3] = "client"

        configuration.moveScreen(named: "server", toRow: 1, column: 3)

        #expect(configuration.gridScreens[1][2] == "client")
        #expect(configuration.gridScreens[1][3] == "server")
    }
}
