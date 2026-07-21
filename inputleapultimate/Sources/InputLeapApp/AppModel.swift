import AppKit
import Foundation
import InputLeapCore
import InputLeapPlatform

enum AppRole: String, Codable {
    case server
    case client
}

enum AppRunState: Equatable {
    case stopped
    case starting
    case running
}

enum ServerConfigType: String, Codable {
    case internalConfig
    case externalConfig
}

struct AppSettings: Codable, Equatable {
    var language = "System Default"
    var screenName = Host.current().localizedName ?? "mac"
    var minimizeToTray = false
    var hideOnStartup = false
    var showTrayIcon = true
    var port = 24_800
    var networkAddress = ""
    var enableTLS = true
    var requireClientCertificate = false
    var logLevel = "Info"
    var logToFile = false
    var logFile = ""
}

struct HotkeyConfiguration: Codable, Equatable, Identifiable {
    var id = UUID()
    var key: String
    var actions: [String] = []
}

struct ServerConfiguration: Codable, Equatable {
    var gridScreens: [[String?]]
    var hotkeys: [HotkeyConfiguration] = []
    var checkClients = false
    var heartbeat = 5_000
    var relativeMouseMoves = false
    var synchronizeScreenSavers = false
    var keepForegroundOnWindows = false
    var ignoreAutoConfigClients = false
    var enableDragAndDrop = true
    var enableClipboard = true
    var clipboardSize = 3_000_000
    var switchAfterWaiting = false
    var switchDelay = 250
    var switchOnDoubleTap = false
    var doubleTapDelay = 250
    var deadCornerTopLeft = false
    var deadCornerTopRight = false
    var deadCornerBottomLeft = false
    var deadCornerBottomRight = false
    var deadCornerSize = 0

    static func initial(screenName: String) -> Self {
        .init(gridScreens: [
            [nil, nil, nil, nil, nil],
            [nil, nil, screenName, nil, nil],
            [nil, nil, nil, nil, nil],
        ])
    }

    mutating func moveScreen(named name: String, toRow row: Int, column: Int) {
        guard gridScreens.indices.contains(row), gridScreens[row].indices.contains(column) else { return }

        for sourceRow in gridScreens.indices {
            for sourceColumn in gridScreens[sourceRow].indices where gridScreens[sourceRow][sourceColumn] == name {
                guard sourceRow != row || sourceColumn != column else { return }
                let displaced = gridScreens[row][column]
                gridScreens[row][column] = name
                gridScreens[sourceRow][sourceColumn] = displaced
                return
            }
        }
    }

    mutating func removeScreen(named name: String) {
        for row in gridScreens.indices {
            for column in gridScreens[row].indices where gridScreens[row][column] == name {
                gridScreens[row][column] = nil
            }
        }
    }
}

@MainActor
final class AppModel: ObservableObject {
    @Published var role: AppRole
    @Published var serverConfigType: ServerConfigType
    @Published var configFile: String
    @Published var serverIP: String
    @Published var autoConfig: Bool
    @Published var settings: AppSettings
    @Published var serverConfiguration: ServerConfiguration
    @Published var runState: AppRunState = .stopped
    @Published var statusText = "Ready"
    @Published var logText = ""
    @Published var showServerConfig = false
    @Published var showSettings = false
    @Published var showAbout = false
    @Published var alertMessage: String?

    let discoveredServers: [String] = []
    let sslFingerprint = ""
    let controlChannelEncrypted = false
    let ipAddresses: String

    private let defaults: UserDefaults
    private let accessibilityTrusted: () -> Bool
    private let serverEngine = ServerSession()
    private var clientEngine: ClientSession
    private var activeRole: AppRole?

    init(
        defaults: UserDefaults = .standard,
        accessibilityTrusted: @escaping () -> Bool = PlatformUtils.requestAccessibilityPermissions
    ) {
        self.defaults = defaults
        self.accessibilityTrusted = accessibilityTrusted

        let decoder = JSONDecoder()
        let savedSettings = defaults.data(forKey: "appSettings").flatMap { try? decoder.decode(AppSettings.self, from: $0) }
        let settings = savedSettings ?? AppSettings()
        self.settings = settings
        self.role = AppRole(rawValue: defaults.string(forKey: "role") ?? "") ?? .client
        self.serverConfigType = ServerConfigType(rawValue: defaults.string(forKey: "serverConfigType") ?? "") ?? .internalConfig
        self.configFile = defaults.string(forKey: "configFile") ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("input-leap.conf").path
        self.serverIP = defaults.string(forKey: "serverIP") ?? ""
        self.autoConfig = defaults.bool(forKey: "autoConfig")
        self.clientEngine = ClientSession(clientName: settings.screenName)
        let addresses = MacOSNetworkInterfaces.ipAddresses()
        self.ipAddresses = addresses.isEmpty ? "Unknown" : addresses.joined(separator: ", ")

        let savedServerConfig = defaults.data(forKey: "serverConfiguration").flatMap { try? decoder.decode(ServerConfiguration.self, from: $0) }
        self.serverConfiguration = savedServerConfig ?? .initial(screenName: settings.screenName)

        serverEngine.onStateChanged = { [weak self] state in
            Task { @MainActor in self?.handleSessionState(state, source: .server) }
        }
        configureClientEngineCallback()
    }

    var isActive: Bool { runState != .stopped }

    func persistMainSettings() {
        defaults.set(role.rawValue, forKey: "role")
        defaults.set(serverConfigType.rawValue, forKey: "serverConfigType")
        defaults.set(configFile, forKey: "configFile")
        defaults.set(serverIP, forKey: "serverIP")
        defaults.set(autoConfig, forKey: "autoConfig")
    }

    func applySettings(_ newSettings: AppSettings) {
        settings = newSettings
        if let data = try? JSONEncoder().encode(newSettings) {
            defaults.set(data, forKey: "appSettings")
        }
    }

    func applyServerConfiguration(_ configuration: ServerConfiguration) {
        serverConfiguration = configuration
        if let data = try? JSONEncoder().encode(configuration) {
            defaults.set(data, forKey: "serverConfiguration")
        }
    }

    func chooseConfigFile() {
        let panel = NSOpenPanel()
        panel.title = "Browse for a InputLeap config file"
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        configFile = url.path
        persistMainSettings()
    }

    func saveServerConfiguration() {
        let panel = NSSavePanel()
        panel.title = "Save configuration as..."
        panel.nameFieldStringValue = "input-leap.conf"
        guard panel.runModal() == .OK, let url = panel.url else { return }

        do {
            try configurationText().write(to: url, atomically: true, encoding: .utf8)
        } catch {
            alertMessage = "Could not save configuration to file.\n\n\(error.localizedDescription)"
        }
    }

    func toggleStartStop() {
        isActive ? stop() : start()
    }

    func start() {
        guard !isActive else { return }
        if role == .client && serverIP.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            statusText = "InputLeap is not running."
            alertMessage = "Enter the server IP before starting InputLeap."
            return
        }
        guard accessibilityTrusted() else {
            statusText = "InputLeap is not running."
            alertMessage = "Allow InputLeap in System Settings → Privacy & Security → Accessibility."
            return
        }
        guard !settings.enableTLS else {
            statusText = "InputLeap is not running."
            alertMessage = "TLS is enabled, but the native control channel has no certificate transport configured. Disable Enable SSL to start an unencrypted connection."
            return
        }
        persistMainSettings()
        activeRole = role
        runState = .starting
        statusText = "InputLeap is starting."

        switch role {
        case .server:
            do {
                try serverEngine.start(port: UInt16(clamping: settings.port))
                appendLog("INFO", "InputLeap server is starting on port \(settings.port).")
            } catch {
                activeRole = nil
                runState = .stopped
                statusText = "InputLeap is not running."
                alertMessage = error.localizedDescription
                appendLog("ERROR", "Failed to start server: \(error.localizedDescription)")
            }
        case .client:
            let host = serverIP.trimmingCharacters(in: .whitespacesAndNewlines)
            clientEngine = ClientSession(clientName: settings.screenName)
            configureClientEngineCallback()
            clientEngine.connect(host: host, port: UInt16(clamping: settings.port))
            appendLog("INFO", "Connecting to \(host):\(settings.port).")
        }
    }

    func stop() {
        guard let activeRole else { return }
        switch activeRole {
        case .server: serverEngine.stop()
        case .client: clientEngine.disconnect()
        }
        self.activeRole = nil
        runState = .stopped
        statusText = "InputLeap is not running."
        appendLog("INFO", "InputLeap stopped.")
    }

    func reload() {
        guard isActive else { return }
        stop()
        Task { @MainActor in
            try? await Task.sleep(for: .milliseconds(150))
            start()
        }
    }

    func appendLog(_ level: String, _ message: String) {
        logText += "[\(ISO8601DateFormatter().string(from: Date()))] \(level): \(message)\n"
        let lines = logText.split(separator: "\n", omittingEmptySubsequences: false)
        if lines.count > 10_001 {
            logText = lines.suffix(10_001).joined(separator: "\n")
        }
    }

    func hideMainWindow() {
        NSApp.windows.first { $0.title == "InputLeap" }?.orderOut(nil)
    }

    func showMainWindow() {
        NSApp.activate(ignoringOtherApps: true)
        NSApp.windows.first { $0.title == "InputLeap" }?.makeKeyAndOrderFront(nil)
    }

    private func handleSessionState(_ state: SessionState, source: AppRole) {
        guard source == activeRole else { return }

        switch state {
        case .disconnected:
            activeRole = nil
            runState = .stopped
            statusText = "InputLeap is not running."
        case .connecting, .handshaking:
            if source == .server {
                runState = .running
                statusText = "InputLeap is running."
            } else {
                runState = .starting
                statusText = "InputLeap is starting."
            }
        case .ready:
            runState = .running
            statusText = "InputLeap is running."
        case .failed(let message):
            activeRole = nil
            runState = .stopped
            statusText = "InputLeap is not running."
            alertMessage = message
            appendLog("ERROR", message)
        }
    }

    private func configureClientEngineCallback() {
        clientEngine.onStateChanged = { [weak self] state in
            Task { @MainActor in self?.handleSessionState(state, source: .client) }
        }
    }

    private func configurationText() -> String {
        let grid = serverConfiguration.gridScreens
        let screens = grid.flatMap { $0 }.compactMap { $0 }
        var output = "section: screens\n"
        screens.forEach { output += "\t\($0):\n" }
        output += "end\n\nsection: links\n"

        for row in grid.indices {
            for column in grid[row].indices {
                guard let name = grid[row][column] else { continue }
                output += "\t\(name):\n"
                if column > 0, let left = grid[row][column - 1] { output += "\t\tleft = \(left)\n" }
                if column + 1 < grid[row].count, let right = grid[row][column + 1] { output += "\t\tright = \(right)\n" }
                if row > 0, let up = grid[row - 1][column] { output += "\t\tup = \(up)\n" }
                if row + 1 < grid.count, let down = grid[row + 1][column] { output += "\t\tdown = \(down)\n" }
            }
        }
        output += "end\n"
        return output
    }
}
