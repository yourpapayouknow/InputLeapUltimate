import AppKit
import Foundation
import InputLeapCore
import InputLeapPlatform
import InputLeapProtocol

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
    private enum ClipboardRoute: Equatable {
        case client(host: String)
        case server(ServerClipboardPeer)

        var host: String {
            switch self {
            case .client(let host): host
            case .server(let peer): peer.host
            }
        }
    }

    private struct LocalFileOffer {
        let route: ClipboardRoute
        let files: [UUID: URL]
        let items: [UUID: FileClipboardItem]
    }

    private struct FileTransferReceiverKey: Equatable {
        let role: AppRole
        let destination: URL
    }

    @Published var role: AppRole
    @Published var serverConfigType: ServerConfigType
    @Published var configFile: String
    @Published var serverIP: String
    @Published var autoConfig: Bool
    @Published var settings: AppSettings
    @Published var serverConfiguration: ServerConfiguration
    @Published var fileTransferDestination: String
    @Published var runState: AppRunState = .stopped
    @Published var statusText = "Ready"
    @Published var logText = ""
    @Published var showServerConfig = false
    @Published var showSettings = false
    @Published var showAbout = false
    @Published var alertMessage: String?

    let discoveredServers: [String] = []
    @Published private(set) var sslFingerprint: String
    @Published private(set) var controlChannelEncrypted = false
    let ipAddresses: String

    private let defaults: UserDefaults
    private let accessibilityTrusted: () -> Bool
    private let sslDirectory: URL
    private let confirmPeerTrust: @MainActor @Sendable (Data) -> Bool
    private let serverInputCapture: MacOSInputCapture?
    private let pasteboardManager: MacOSPasteboardManager
    private var clipboardSettleDeadline: Date?
    private var clipboardItemSnapshot: Int?
    private let incomingFileOffers = IncomingFileOfferCoordinator()
    private var incomingFileOfferRoute: ClipboardRoute?
    private var incomingFileOfferChangeCount: Int?
    private var serverEngine: ServerSession
    private var clientEngine: ClientSession
    private var fileTransferReceiver: QUICFileTransferReceiver?
    private var fileTransferReceiverKey: FileTransferReceiverKey?
    private var startTask: Task<Void, Never>?
    private var cachedTLSIdentity: ControlTLSIdentity?
    private var clipboardMonitorTask: Task<Void, Never>?
    private var explicitFileTransferTasks: [UUID: Task<Void, Never>] = [:]
    private var delayedFileTransferTasks: [UUID: (token: UUID, task: Task<Void, Never>)] = [:]
    private var localFileOffers: [UUID: LocalFileOffer] = [:]
    private var activeRole: AppRole?
    private var activeControlChannelUsesTLS = false

    init(
        defaults: UserDefaults = .standard,
        accessibilityTrusted: @escaping () -> Bool = PlatformUtils.requestAccessibilityPermissions,
        sslDirectory: URL = AppModel.defaultInputLeapSSLDirectory,
        confirmPeerTrust: @escaping @MainActor @Sendable (Data) -> Bool = AppModel.confirmPeerTrust,
        serverInputCapture: MacOSInputCapture? = MacOSInputCapture(),
        pasteboardManager: MacOSPasteboardManager = MacOSPasteboardManager()
    ) {
        self.defaults = defaults
        self.accessibilityTrusted = accessibilityTrusted
        self.sslDirectory = sslDirectory
        self.confirmPeerTrust = confirmPeerTrust
        self.serverInputCapture = serverInputCapture
        self.pasteboardManager = pasteboardManager

        let decoder = JSONDecoder()
        let savedSettings = defaults.data(forKey: "appSettings").flatMap { try? decoder.decode(AppSettings.self, from: $0) }
        let settings = savedSettings ?? AppSettings()
        self.settings = settings
        let localFingerprintURL = sslDirectory
            .appendingPathComponent("Fingerprints/Local.txt")
        let localFingerprint = try? readInputLeapSHA256Fingerprints(at: localFingerprintURL).first
        self.sslFingerprint = settings.enableTLS
            ? localFingerprint.map(formatInputLeapFingerprint) ?? ""
            : ""
        self.role = AppRole(rawValue: defaults.string(forKey: "role") ?? "") ?? .client
        self.serverConfigType = ServerConfigType(rawValue: defaults.string(forKey: "serverConfigType") ?? "") ?? .internalConfig
        self.configFile = defaults.string(forKey: "configFile") ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("input-leap.conf").path
        self.serverIP = defaults.string(forKey: "serverIP") ?? ""
        self.autoConfig = defaults.bool(forKey: "autoConfig")
        self.serverEngine = ServerSession()
        self.clientEngine = ClientSession(clientName: settings.screenName)
        self.fileTransferDestination = defaults.string(forKey: "fileTransferDestination")
            ?? Self.defaultFileTransferDirectory.path
        let addresses = MacOSNetworkInterfaces.ipAddresses()
        self.ipAddresses = addresses.isEmpty ? "Unknown" : addresses.joined(separator: ", ")

        let savedServerConfig = defaults.data(forKey: "serverConfiguration").flatMap { try? decoder.decode(ServerConfiguration.self, from: $0) }
        self.serverConfiguration = savedServerConfig ?? .initial(screenName: settings.screenName)

        configureServerEngineCallback()
        configureClientEngineCallback()
        /* 监控常驻：是否播报由 pollClipboard 内的运行状态门控，避免生命周期的任何
         * 状态抖动把它永久停掉（历史上 Mac→Windows 剪贴板曾因此静默失效）。 */
        startClipboardMonitoring()
        appendLog("INFO", "clipboard monitoring started (persistent)")
    }

    var isActive: Bool { runState != .stopped }
    var fileTransferEnabled: Bool { serverConfiguration.enableDragAndDrop }
    var canSendFile: Bool { fileTransferEnabled && runState == .running }

    func persistMainSettings() {
        defaults.set(role.rawValue, forKey: "role")
        defaults.set(serverConfigType.rawValue, forKey: "serverConfigType")
        defaults.set(configFile, forKey: "configFile")
        defaults.set(serverIP, forKey: "serverIP")
        defaults.set(autoConfig, forKey: "autoConfig")
    }

    func applySettings(_ newSettings: AppSettings) {
        settings = newSettings
        if newSettings.enableTLS {
            let url = sslDirectory.appendingPathComponent("Fingerprints/Local.txt")
            sslFingerprint = (try? readInputLeapSHA256Fingerprints(at: url).first)
                .map(formatInputLeapFingerprint) ?? ""
        } else {
            sslFingerprint = ""
        }
        if let data = try? JSONEncoder().encode(newSettings) {
            defaults.set(data, forKey: "appSettings")
        }
    }

    func applyServerConfiguration(_ configuration: ServerConfiguration) {
        let fileTransferChanged = serverConfiguration.enableDragAndDrop != configuration.enableDragAndDrop
        serverConfiguration = configuration
        if let data = try? JSONEncoder().encode(configuration) {
            defaults.set(data, forKey: "serverConfiguration")
        }
        if fileTransferChanged {
            if configuration.enableDragAndDrop, activeRole == .server {
                reload()
            } else {
                refreshFileTransferReceiver()
            }
        }
    }

    func applyFileTransferSettings(enabled: Bool, destination: String) {
        let path = destination.trimmingCharacters(in: .whitespacesAndNewlines)
        let newDestination = path.isEmpty ? Self.defaultFileTransferDirectory.path : path
        let destinationChanged = fileTransferDestination != newDestination
        fileTransferDestination = newDestination
        defaults.set(newDestination, forKey: "fileTransferDestination")

        var configuration = serverConfiguration
        configuration.enableDragAndDrop = enabled
        if configuration != serverConfiguration {
            applyServerConfiguration(configuration)
        } else if destinationChanged {
            refreshFileTransferReceiver()
        }
    }

    func chooseConfigFile() {
        let panel = NSOpenPanel()
        panel.title = AppLocalization.text("Browse for a InputLeap config file", language: settings.language)
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        configFile = url.path
        persistMainSettings()
    }

    func saveServerConfiguration() {
        let panel = NSSavePanel()
        panel.title = AppLocalization.text("Save configuration as...", language: settings.language)
        panel.nameFieldStringValue = "input-leap.conf"
        guard panel.runModal() == .OK, let url = panel.url else { return }

        do {
            try configurationText().write(to: url, atomically: true, encoding: .utf8)
        } catch {
            alertMessage = "Could not save configuration to file.\n\n\(error.localizedDescription)"
        }
    }

    func chooseAndSendFile() {
        guard fileTransferEnabled else {
            alertMessage = "File transfer is disabled."
            return
        }
        guard runState == .running, let activeRole else {
            alertMessage = "File transfer requires an active InputLeap connection."
            return
        }
        let host: String?
        switch activeRole {
        case .client:
            let value = serverIP.trimmingCharacters(in: .whitespacesAndNewlines)
            host = value.isEmpty ? nil : value
        case .server:
            host = serverEngine.fileTransferPeerHost()
        }
        guard let host else {
            alertMessage = "Switch to a connected client screen before sending a file."
            return
        }

        let panel = NSOpenPanel()
        panel.title = AppLocalization.text("Send File...", language: settings.language)
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let fileURL = panel.url else { return }

        do {
            let security = try makeFileTransferSecurity(for: activeRole)
            let resourceValues = try fileURL.resourceValues(forKeys: [.fileSizeKey])
            let fileSize = UInt64(resourceValues.fileSize ?? 0)
            guard fileSize <= 256 * 1024 * 1024 else {
                alertMessage = "File exceeds the 256MiB limit."
                appendLog("ERROR", "File \(fileURL.lastPathComponent) exceeds 256MiB limit. Transfer aborted.")
                return
            }
            let sender = try QUICFileTransferSender(
                identity: security.identity,
                trustedPeerCertificateSHA256: security.trustedFingerprints
            )
            appendLog("INFO", "Sending file \(fileURL.lastPathComponent) to \(host).")
            let taskID = UUID()
            explicitFileTransferTasks[taskID] = Task { [weak self] in
                guard let self else { return }
                defer { explicitFileTransferTasks.removeValue(forKey: taskID) }
                do {
                    try await sender.sendFile(at: fileURL, host: host)
                    appendLog("INFO", "File sent: \(fileURL.lastPathComponent).")
                } catch is CancellationError {
                    return
                } catch {
                    alertMessage = error.localizedDescription
                    appendLog("ERROR", "File transfer failed: \(error.localizedDescription)")
                }
            }
        } catch {
            alertMessage = error.localizedDescription
            appendLog("ERROR", "File transfer unavailable: \(error.localizedDescription)")
        }
    }

    func openReceivedFilesFolder() {
        let url = fileTransferDestinationURL
        do {
            try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
            NSWorkspace.shared.open(url)
        } catch {
            alertMessage = error.localizedDescription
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
        persistMainSettings()
        let requestedRole = role
        activeRole = requestedRole
        activeControlChannelUsesTLS = settings.enableTLS
        controlChannelEncrypted = false
        runState = .starting
        statusText = "InputLeap is starting."

        // 在后台载入钥匙串身份，避免阻塞按钮与窗口事件。
        startTask = Task { [weak self] in
            guard let self else { return }
            do {
                let tlsConfiguration = try await prepareTLSConfiguration(for: requestedRole)
                guard !Task.isCancelled,
                      activeRole == requestedRole,
                      runState == .starting else { return }
                startSession(role: requestedRole, tlsConfiguration: tlsConfiguration)
            } catch {
                guard !Task.isCancelled, activeRole == requestedRole else { return }
                activeRole = nil
                activeControlChannelUsesTLS = false
                controlChannelEncrypted = false
                runState = .stopped
                statusText = "InputLeap is not running."
                alertMessage = error.localizedDescription
                appendLog("ERROR", error.localizedDescription)
            }
            startTask = nil
        }
    }

    // 使用准备好的 TLS 配置启动网络会话。
    private func startSession(role: AppRole, tlsConfiguration: ControlTLSConfiguration?) {
        switch role {
        case .server:
            do {
                serverEngine = ServerSession(
                    tlsConfiguration: tlsConfiguration,
                    screenLayout: ServerScreenLayout(
                        localScreenName: settings.screenName,
                        gridScreens: serverConfiguration.gridScreens
                    ),
                    inputCapture: serverInputCapture
                )
                configureServerEngineCallback()
                try serverEngine.start(port: UInt16(clamping: settings.port))
                if let tlsConfiguration {
                    sslFingerprint = formatInputLeapFingerprint(tlsConfiguration.localCertificateSHA256)
                }
                appendLog("INFO", "InputLeap server is starting on port \(settings.port).")
            } catch {
                activeRole = nil
                activeControlChannelUsesTLS = false
                controlChannelEncrypted = false
                runState = .stopped
                statusText = "InputLeap is not running."
                alertMessage = error.localizedDescription
                appendLog("ERROR", "Failed to start server: \(error.localizedDescription)")
            }
        case .client:
            let host = serverIP.trimmingCharacters(in: .whitespacesAndNewlines)
            clientEngine = ClientSession(
                clientName: settings.screenName,
                tlsConfiguration: tlsConfiguration
            )
            configureClientEngineCallback()
            clientEngine.connect(host: host, port: UInt16(clamping: settings.port))
            appendLog("INFO", "Connecting to \(host):\(settings.port).")
        }
    }

    func stop() {
        guard let activeRole else { return }
        startTask?.cancel()
        startTask = nil
        cancelAllFileTransferTasks()
        cancelIncomingFileOffer(notifyPeer: false, reason: "session stopped")
        fileTransferReceiver?.stop()
        fileTransferReceiver = nil
        fileTransferReceiverKey = nil
        switch activeRole {
        case .server: serverEngine.stop()
        case .client: clientEngine.disconnect()
        }
        self.activeRole = nil
        activeControlChannelUsesTLS = false
        controlChannelEncrypted = false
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
        let line = "[\(ISO8601DateFormatter().string(from: Date()))] \(level): \(message)\n"
        logText += line
        let lines = logText.split(separator: "\n", omittingEmptySubsequences: false)
        if lines.count > 10_001 {
            logText = lines.suffix(10_001).joined(separator: "\n")
        }
        if settings.logToFile {
            let path = settings.logFile.isEmpty
                ? NSHomeDirectory() + "/Library/Logs/InputLeap-app.log"
                : (settings.logFile as NSString).expandingTildeInPath
            let url = URL(fileURLWithPath: path)
            try? FileManager.default.createDirectory(
                at: url.deletingLastPathComponent(),
                withIntermediateDirectories: true
            )
            if let data = line.data(using: .utf8) {
                if let handle = try? FileHandle(forWritingTo: url) {
                    handle.seekToEndOfFile()
                    handle.write(data)
                    try? handle.close()
                } else {
                    try? data.write(to: url)
                }
            }
        }
    }

    func hideMainWindow() {
        NSApp.setActivationPolicy(.accessory)
        NSApp.hide(nil)
    }

    func showMainWindow() {
        NSApp.setActivationPolicy(.regular)
        NSApp.unhide(nil)
        NSApp.activate(ignoringOtherApps: true)
        NSApp.windows.first { $0.title == "InputLeap" }?.makeKeyAndOrderFront(nil)
    }

    private func handleSessionState(_ state: SessionState, source: AppRole) {
        guard source == activeRole else { return }

        switch state {
        case .disconnected:
            cancelAllFileTransferTasks()
            cancelIncomingFileOffer(notifyPeer: false, reason: "session ended")
            fileTransferReceiver?.stop()
            fileTransferReceiver = nil
            fileTransferReceiverKey = nil
            activeRole = nil
            activeControlChannelUsesTLS = false
            controlChannelEncrypted = false
            runState = .stopped
            statusText = "InputLeap is not running."
        case .connecting, .handshaking:
            if source == .client {
                cancelAllFileTransferTasks()
            }
            controlChannelEncrypted = activeControlChannelUsesTLS
            if source == .server {
                runState = .running
                statusText = "InputLeap is running."
            } else {
                runState = .starting
                statusText = "InputLeap is starting."
            }
        case .ready:
            controlChannelEncrypted = activeControlChannelUsesTLS
            runState = .running
            statusText = "InputLeap is running."
            refreshFileTransferReceiver()
        case .failed(let message):
            cancelAllFileTransferTasks()
            cancelIncomingFileOffer(notifyPeer: false, reason: "session failed")
            fileTransferReceiver?.stop()
            fileTransferReceiver = nil
            fileTransferReceiverKey = nil
            activeRole = nil
            activeControlChannelUsesTLS = false
            controlChannelEncrypted = false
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
        clientEngine.onClipboardSnapshot = { [weak self] snapshot in
            Task { @MainActor in
                guard let self else { return }
                let host = self.serverIP.trimmingCharacters(in: .whitespacesAndNewlines)
                self.receiveRemoteClipboardSnapshot(snapshot, from: .client(host: host))
            }
        }
        clientEngine.onFileClipboardMessage = { [weak self] message in
            Task { @MainActor in
                guard let self else { return }
                let host = self.serverIP.trimmingCharacters(in: .whitespacesAndNewlines)
                self.handleFileClipboardMessage(message, from: .client(host: host))
            }
        }
    }

    private func configureServerEngineCallback() {
        serverEngine.onStateChanged = { [weak self] state in
            Task { @MainActor in self?.handleSessionState(state, source: .server) }
        }
        serverEngine.onClipboardSnapshot = { [weak self] snapshot, peer in
            Task { @MainActor in
                self?.receiveRemoteClipboardSnapshot(snapshot, from: .server(peer))
            }
        }
        serverEngine.onFileClipboardMessage = { [weak self] message, peer in
            Task { @MainActor in
                self?.handleFileClipboardMessage(message, from: .server(peer))
            }
        }
        serverEngine.onClipboardPeerDisconnected = { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                self.cancelIncomingFileOffer(notifyPeer: false, reason: "peer disconnected")
                self.cancelAllFileTransferTasks()
            }
        }
    }

    private func refreshFileTransferReceiver() {
        guard let activeRole, fileTransferEnabled else {
            fileTransferReceiver?.stop()
            fileTransferReceiver = nil
            fileTransferReceiverKey = nil
            return
        }
        let key = FileTransferReceiverKey(
            role: activeRole,
            destination: fileTransferDestinationURL
        )
        if fileTransferReceiver != nil, fileTransferReceiverKey == key {
            return
        }
        fileTransferReceiver?.stop()
        fileTransferReceiver = nil
        fileTransferReceiverKey = nil

        do {
            let destination = key.destination
            try FileManager.default.createDirectory(at: destination, withIntermediateDirectories: true)
            let security = try makeFileTransferSecurity(for: activeRole)
            let receiver = try QUICFileTransferReceiver(
                destinationDirectory: destination,
                delayedCacheDirectory: Self.incomingFileTransferCacheDirectory,
                identity: security.identity,
                trustedPeerCertificateSHA256: security.trustedFingerprints,
                onEvent: { [weak self] event in
                    Task { @MainActor [weak self] in
                        guard let self else { return }
                        switch event {
                        case .listening(let port):
                            self.appendLog("INFO", "File transfer receiver is listening on port \(port).")
                        case .restarting(let reason):
                            self.appendLog("WARNING", "File transfer receiver restarting: \(reason)")
                        case .failed(let reason):
                            self.appendLog("WARNING", "File transfer receiver error: \(reason)")
                        }
                    }
                },
                onFileReceived: { [weak self] transferID, url in
                    Task { @MainActor [weak self] in
                        self?.handleIncomingFileReceived(transferID: transferID, url: url)
                    }
                }
            )
            try receiver.start()
            fileTransferReceiver = receiver
            fileTransferReceiverKey = key
        } catch {
            appendLog("WARNING", "File transfer receiver unavailable: \(error.localizedDescription)")
        }
    }

    private func startClipboardMonitoring() {
        clipboardMonitorTask?.cancel()
        clipboardMonitorTask = Task { @MainActor [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .milliseconds(250))
                guard !Task.isCancelled else { return }
                self?.pollClipboard()
            }
        }
    }

    private func stopClipboardMonitoring() {
        clipboardMonitorTask?.cancel()
        clipboardMonitorTask = nil
        cancelDelayedFileTransferTasks()
        localFileOffers.removeAll()
        cancelIncomingFileOffer(notifyPeer: false, reason: "monitoring stopped")
    }

    private func pollClipboard() {
        guard runState == .running else { return }
        applyIncomingFileActions(incomingFileOffers.expire())
        if pasteboardManager.hasChanged() {
            cancelIncomingFileOffer(notifyPeer: true, reason: "local clipboard changed")
            /* 落定去抖：粘贴板写入可能是渐进的（外部脚本/大量文件），延迟 400ms 再读，
             * 避免只播报部分条目。 */
            clipboardSettleDeadline = Date().addingTimeInterval(0.6)
            return
        }
        guard let settle = clipboardSettleDeadline, Date() >= settle else { return }
        clipboardSettleDeadline = nil

        if pasteboardManager.itemCount() > 1 {
            /* 文件条目可能仍在渐进写入：等条目数稳定后再读。 */
            let itemsNow = pasteboardManager.itemCount()
            clipboardSettleDeadline = Date().addingTimeInterval(0.3)
            if let lastItems = clipboardItemSnapshot, lastItems == itemsNow {
                clipboardSettleDeadline = nil
            } else {
                clipboardItemSnapshot = itemsNow
                return
            }
        } else {
            clipboardItemSnapshot = nil
        }

        localFileOffers.removeAll()
        let before = pasteboardManager.currentChangeCount()
        let snapshot = pasteboardManager.readSnapshot()
        if pasteboardManager.currentChangeCount() != before {
            /* 写入进行中读到了部分条目：丢弃本次快照，下一轮等写完再播报。 */
            pasteboardManager.forceRefresh()
            appendLog("INFO", "clipboard changed while reading; retrying next poll")
            return
        }
        if fileTransferEnabled, !snapshot.fileURLs.isEmpty {
            appendLog("INFO", "sharing \(snapshot.fileURLs.count) file(s)")
            advertiseCopiedFiles(snapshot.fileURLs, fallbackText: snapshot.text)
        } else if let image = snapshot.image {
            advertiseCopiedImage(image, fallbackText: snapshot.text)
        } else if let text = snapshot.text {
            advertiseCopiedText(text)
        }
    }

    private func advertiseCopiedText(_ text: String) {
        guard let route = currentClipboardRoute() else {
            appendLog("WARNING", "clipboard share skipped: no connected peer")
            return
        }
        do {
            try sendClipboardSnapshot(ClipboardSnapshot(text: text), to: route)
            appendLog("INFO", "shared clipboard text (\(text.count) chars)")
        } catch {
            appendLog("WARNING", "Could not share copied text: \(error.localizedDescription)")
        }
    }

    private func advertiseCopiedImage(
        _ image: MacOSPasteboardImage,
        fallbackText: String?
    ) {
        guard let route = currentClipboardRoute() else {
            appendLog("WARNING", "clipboard image skipped: no connected peer")
            return
        }
        let protocolImage: ClipboardImage = switch image {
        case .bitmap(let data): .bitmap(data)
        case .png(let data): .png(data)
        }
        do {
            try sendClipboardSnapshot(
                ClipboardSnapshot(image: protocolImage, text: fallbackText),
                to: route
            )
            appendLog("INFO", "shared clipboard image")
        } catch {
            appendLog("WARNING", "Could not share copied image: \(error.localizedDescription)")
        }
    }

    private func directorySize(at url: URL, limit: UInt64) -> UInt64 {
        var size: UInt64 = 0
        guard let enumerator = FileManager.default.enumerator(
            at: url,
            includingPropertiesForKeys: [.fileSizeKey, .isRegularFileKey]
        ) else { return 0 }
        for case let fileURL as URL in enumerator {
            if let values = try? fileURL.resourceValues(forKeys: [.fileSizeKey, .isRegularFileKey]),
               values.isRegularFile == true {
                size += UInt64(values.fileSize ?? 0)
                if size > limit {
                    break
                }
            }
        }
        return size
    }

    private func advertiseCopiedFiles(_ urls: [URL], fallbackText: String?) {
        var files: [UUID: URL] = [:]
        var items: [FileClipboardItem] = []
        let limit: UInt64 = 256 * 1024 * 1024

        for url in urls {
            guard let values = try? url.resourceValues(
                forKeys: [
                    .isRegularFileKey,
                    .isDirectoryKey,
                    .fileSizeKey,
                    .contentModificationDateKey,
                ]
            ) else {
                continue
            }
            let kind: FileClipboardItemKind
            var size: UInt64 = 0
            if values.isRegularFile == true {
                kind = .file
                size = UInt64(max(0, values.fileSize ?? 0))
                if size > limit {
                    appendLog("WARNING", "File \(url.lastPathComponent) exceeds 256MiB limit and will be skipped.")
                    continue
                }
            } else if values.isDirectory == true {
                kind = .directory
                let dirSize = directorySize(at: url, limit: limit)
                if dirSize > limit {
                    appendLog("WARNING", "Directory \(url.lastPathComponent) uncompressed size exceeds 256MiB limit and will be skipped.")
                    continue
                }
                size = 0
            } else {
                continue
            }

            let itemID = UUID()
            guard let item = try? FileClipboardItem(
                id: itemID,
                name: url.lastPathComponent,
                kind: kind,
                size: size,
                modifiedAtMilliseconds: values.contentModificationDate.map {
                    Int64($0.timeIntervalSince1970 * 1_000)
                },
                archiveFormat: kind == .directory ? .zip : nil
            ) else {
                continue
            }
            items.append(item)
            files[itemID] = url
        }

        guard !items.isEmpty,
              let offer = try? FileClipboardOffer(id: UUID(), items: items),
              let route = currentClipboardRoute() else {
            return
        }

        do {
            let snapshot = ClipboardSnapshot(text: fallbackText, fileOffer: offer)
            let offersFiles: Bool
            switch route {
            case .client:
                if clientEngine.supportsAtomicFileClipboard() {
                    try clientEngine.sendClipboardSnapshot(snapshot)
                    offersFiles = true
                } else if clientEngine.supportsFileClipboard() {
                    try clientEngine.sendFileClipboard(.offer(offer))
                    offersFiles = true
                } else {
                    try clientEngine.sendClipboardSnapshot(
                        ClipboardSnapshot(text: fallbackText)
                    )
                    offersFiles = false
                }
            case .server(let peer):
                if peer.supportsAtomicClipboard {
                    try serverEngine.sendClipboardSnapshot(snapshot, to: peer)
                    offersFiles = true
                } else if peer.supportsFileClipboard {
                    try serverEngine.sendFileClipboard(.offer(offer), to: peer)
                    offersFiles = true
                } else {
                    try serverEngine.sendClipboardSnapshot(
                        ClipboardSnapshot(text: fallbackText),
                        to: peer
                    )
                    offersFiles = false
                }
            }
            if offersFiles {
                localFileOffers = [
                    offer.id: LocalFileOffer(
                        route: route,
                        files: files,
                        items: Dictionary(uniqueKeysWithValues: items.map { ($0.id, $0) })
                    ),
                ]
                appendLog("INFO", "Shared \(items.count) item(s) for delayed paste.")
            }
        } catch {
            appendLog("WARNING", "Could not share copied files: \(error.localizedDescription)")
        }
    }

    private func currentClipboardRoute() -> ClipboardRoute? {
        guard let activeRole else { return nil }
        switch activeRole {
        case .client:
            let host = serverIP.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !host.isEmpty, clientEngine.clipboardProtocolMinor() != nil else { return nil }
            return .client(host: host)
        case .server:
            return serverEngine.clipboardPeer().map(ClipboardRoute.server)
        }
    }

    private func sendClipboardSnapshot(
        _ snapshot: ClipboardSnapshot,
        to route: ClipboardRoute
    ) throws {
        switch route {
        case .client:
            try clientEngine.sendClipboardSnapshot(snapshot)
        case .server(let peer):
            try serverEngine.sendClipboardSnapshot(snapshot, to: peer)
        }
    }

    private func receiveRemoteClipboardSnapshot(
        _ snapshot: ClipboardSnapshot,
        from route: ClipboardRoute
    ) {
        guard runState == .running, acceptsClipboardRoute(route) else { return }
        if fileTransferEnabled, let offer = snapshot.fileOffer {
            receiveRemoteFileOffer(offer, from: route)
            return
        }
        cancelIncomingFileOffer(notifyPeer: true, reason: "superseded by clipboard update")
        if let image = snapshot.image {
            localFileOffers.removeAll()
            let platformImage: MacOSPasteboardImage = switch image {
            case .bitmap(let data): .bitmap(data)
            case .png(let data): .png(data)
            }
            pasteboardManager.setImage(platformImage)
            return
        }
        guard let text = snapshot.text else { return }
        localFileOffers.removeAll()
        pasteboardManager.setText(text)
    }

    private func handleFileClipboardMessage(
        _ message: FileClipboardMessage,
        from route: ClipboardRoute
    ) {
        guard fileTransferEnabled,
              runState == .running,
              acceptsClipboardRoute(route) else {
            return
        }
        switch message {
        case .offer(let offer):
            receiveRemoteFileOffer(offer, from: route)
        case .request(let request):
            sendRequestedFiles(request, to: route)
        case .cancel(let request):
            cancelDelayedFileTransferTasks(request.itemIDs)
            applyIncomingFileActions(
                incomingFileOffers.cancel(offerID: request.offerID, itemIDs: request.itemIDs)
            )
        }
    }

    private func acceptsClipboardRoute(_ route: ClipboardRoute) -> Bool {
        switch (activeRole, route) {
        case (.some(.client), .client), (.some(.server), .server):
            true
        default:
            false
        }
    }

    private func receiveRemoteFileOffer(
        _ offer: FileClipboardOffer,
        from route: ClipboardRoute
    ) {
        localFileOffers.removeAll()
        if incomingFileOffers.hasActiveOffer {
            cancelIncomingFileOffer(notifyPeer: true, reason: "superseded by new offer")
        }
        incomingFileOfferRoute = route
        incomingFileOfferChangeCount = pasteboardManager.currentChangeCount()
        applyIncomingFileActions(incomingFileOffers.start(offer: offer))
        if incomingFileOffers.hasActiveOffer {
            appendLog("INFO", "Receiving \(offer.items.count) item(s) for paste.")
        }
    }

    private func applyIncomingFileActions(
        _ actions: [IncomingFileOfferCoordinator.Action],
        notifyPeer: Bool = true
    ) {
        for action in actions {
            switch action {
            case .request(let request):
                if notifyPeer {
                    sendFileClipboardMessage(.request(request), to: incomingFileOfferRoute)
                }
            case .cancel(let request):
                if notifyPeer {
                    sendFileClipboardMessage(.cancel(request), to: incomingFileOfferRoute)
                }
            case .publish(let urls):
                publishIncomingFiles(urls)
            case .drop(let reason):
                incomingFileOfferRoute = nil
                incomingFileOfferChangeCount = nil
                appendLog("WARNING", "Incoming files dropped: \(reason).")
            }
        }
    }

    private func cancelIncomingFileOffer(notifyPeer: Bool, reason: String) {
        applyIncomingFileActions(
            incomingFileOffers.cancelAll(reason: reason),
            notifyPeer: notifyPeer
        )
    }

    private func sendFileClipboardMessage(
        _ message: FileClipboardMessage,
        to route: ClipboardRoute?
    ) {
        guard let route else { return }
        switch route {
        case .client:
            try? clientEngine.sendFileClipboard(message)
        case .server(let peer):
            try? serverEngine.sendFileClipboard(message, to: peer)
        }
    }

    private func publishIncomingFiles(_ urls: [URL]) {
        defer {
            incomingFileOfferRoute = nil
            incomingFileOfferChangeCount = nil
        }
        guard let expected = incomingFileOfferChangeCount,
              pasteboardManager.currentChangeCount() == expected else {
            appendLog("WARNING", "Incoming files dropped: clipboard changed while receiving.")
            return
        }
        if pasteboardManager.setFileURLs(urls) {
            appendLog("INFO", "Received \(urls.count) file(s) ready to paste.")
        } else {
            appendLog("WARNING", "Could not publish received files to clipboard.")
        }
    }

    private func handleIncomingFileReceived(transferID: UUID?, url: URL) {
        guard let transferID,
              let item = incomingFileOffers.item(for: transferID) else { return }
        if item.kind == .directory {
            let expectedName = item.name
            Task.detached { [weak self] in
                do {
                    let extractedURL = try await MacOSFolderArchive.extractZIP(
                        at: url,
                        into: url.deletingLastPathComponent()
                            .appendingPathComponent("expanded", isDirectory: true),
                        expectedDirectoryName: expectedName
                    )
                    await self?.completeIncomingFile(transferID: transferID, url: extractedURL)
                } catch {
                    await self?.failIncomingFile(transferID: transferID, reason: "folder extraction failed")
                }
            }
        } else {
            completeIncomingFile(transferID: transferID, url: url)
        }
    }

    private func completeIncomingFile(transferID: UUID, url: URL) {
        applyIncomingFileActions(
            incomingFileOffers.complete(itemID: transferID, url: url)
        )
    }

    private func failIncomingFile(transferID: UUID, reason: String) {
        applyIncomingFileActions(
            incomingFileOffers.fail(itemID: transferID, reason: reason)
        )
    }

    private func sendRequestedFiles(
        _ request: FileClipboardRequest,
        to route: ClipboardRoute
    ) {
        guard let localOffer = localFileOffers[request.offerID],
              localOffer.route == route,
              let activeRole else {
            return
        }

        let security: (identity: ControlTLSIdentity, trustedFingerprints: [Data])
        do {
            security = try makeFileTransferSecurity(for: activeRole)
        } catch {
            appendLog("ERROR", "Delayed file paste unavailable: \(error.localizedDescription)")
            for itemID in request.itemIDs {
                cancelDelayedPaste(request: request, itemID: itemID, to: route)
            }
            return
        }

        var launchIndex = 0
        for itemID in request.itemIDs {
            guard let fileURL = localOffer.files[itemID],
                  let item = localOffer.items[itemID] else {
                continue
            }
            let stagger = launchIndex
            launchIndex += 1
            appendLog("INFO", "Delayed paste requested: \(fileURL.lastPathComponent).")
            delayedFileTransferTasks.removeValue(forKey: itemID)?.task.cancel()
            let token = UUID()
            delayedFileTransferTasks[itemID] = (
                token,
                Task { [weak self] in
                    guard let self else { return }
                    defer { finishDelayedFileTransfer(itemID: itemID, token: token) }
                    if stagger > 0 {
                        try? await Task.sleep(nanoseconds: UInt64(stagger) * 30_000_000)
                    }
                    var stagingDirectory: URL?
                    defer {
                        if let stagingDirectory {
                            _ = Task.detached(priority: .utility) {
                                try? FileManager.default.removeItem(at: stagingDirectory)
                            }
                        }
                    }
                    do {
                        let transferURL: URL
                        if item.kind == .directory {
                            let totalSize = directorySize(at: fileURL, limit: 256 * 1024 * 1024)
                            guard totalSize <= 256 * 1024 * 1024 else {
                                throw NSError(domain: "QUICFileTransfer", code: 3, userInfo: [NSLocalizedDescriptionKey: "Directory uncompressed size exceeds 256MiB limit"])
                            }
                            let directory = Self.outgoingFileTransferCacheDirectory
                                .appendingPathComponent(itemID.uuidString, isDirectory: true)
                            let archiveURL = directory.appendingPathComponent("\(item.name).zip")
                            stagingDirectory = directory
                            try await MacOSFolderArchive.createZIP(
                                from: fileURL,
                                at: archiveURL
                            )
                            transferURL = archiveURL
                        } else {
                            transferURL = fileURL
                        }
                        var lastError: Error?
                        for attempt in 1...3 {
                            do {
                                let sender = try QUICFileTransferSender(
                                    identity: security.identity,
                                    trustedPeerCertificateSHA256: security.trustedFingerprints
                                )
                                try await sender.sendFile(
                                    at: transferURL,
                                    host: route.host,
                                    transferID: itemID
                                )
                                lastError = nil
                                break
                            } catch is CancellationError {
                                return
                            } catch {
                                lastError = error
                                appendLog(
                                    "WARNING",
                                    "Delayed paste attempt \(attempt) failed for \(fileURL.lastPathComponent): \(error.localizedDescription)"
                                )
                                if attempt < 3 {
                                    try? await Task.sleep(nanoseconds: 250_000_000)
                                }
                            }
                        }
                        if let lastError {
                            appendLog(
                                "ERROR",
                                "Delayed paste failed for \(fileURL.lastPathComponent): \(lastError.localizedDescription)"
                            )
                            cancelDelayedPaste(request: request, itemID: itemID, to: route)
                        } else {
                            appendLog("INFO", "Delayed paste sent: \(fileURL.lastPathComponent).")
                        }
                    } catch is CancellationError {
                        return
                    } catch {
                        appendLog(
                            "ERROR",
                            "Delayed paste failed for \(fileURL.lastPathComponent): \(error.localizedDescription)"
                        )
                        cancelDelayedPaste(request: request, itemID: itemID, to: route)
                    }
                }
            )
        }
    }

    private func finishDelayedFileTransfer(itemID: UUID, token: UUID) {
        guard delayedFileTransferTasks[itemID]?.token == token else { return }
        delayedFileTransferTasks.removeValue(forKey: itemID)
    }

    private func cancelDelayedFileTransferTasks(_ itemIDs: [UUID]? = nil) {
        for itemID in itemIDs ?? Array(delayedFileTransferTasks.keys) {
            delayedFileTransferTasks.removeValue(forKey: itemID)?.task.cancel()
        }
    }

    private func cancelAllFileTransferTasks() {
        let explicitTasks = explicitFileTransferTasks.values
        explicitFileTransferTasks.removeAll()
        explicitTasks.forEach { $0.cancel() }
        cancelDelayedFileTransferTasks()
    }

    private func cancelDelayedPaste(
        request: FileClipboardRequest,
        itemID: UUID,
        to route: ClipboardRoute
    ) {
        guard let cancel = try? FileClipboardRequest(
            offerID: request.offerID,
            itemIDs: [itemID]
        ) else {
            return
        }
        switch route {
        case .client:
            try? clientEngine.sendFileClipboard(.cancel(cancel))
        case .server(let peer):
            try? serverEngine.sendFileClipboard(.cancel(cancel), to: peer)
        }
    }

    private func makeFileTransferSecurity(
        for role: AppRole
    ) throws -> (identity: ControlTLSIdentity, trustedFingerprints: [Data]) {
        let identity = try cachedTLSIdentity ?? loadTLSIdentity()
        let fileName = role == .client ? "TrustedServers.txt" : "TrustedClients.txt"
        let fingerprints = try readInputLeapSHA256Fingerprints(
            at: sslDirectory.appendingPathComponent("Fingerprints/\(fileName)")
        )
        return (identity, fingerprints)
    }

    private var fileTransferDestinationURL: URL {
        URL(fileURLWithPath: (fileTransferDestination as NSString).expandingTildeInPath)
    }

    // 异步准备并缓存进程生命周期内复用的 TLS 身份。
    private func prepareTLSConfiguration(
        for role: AppRole
    ) async throws -> ControlTLSConfiguration? {
        guard settings.enableTLS else { return nil }
        let identity: ControlTLSIdentity
        if let cachedTLSIdentity {
            identity = cachedTLSIdentity
        } else {
            let pemURL = sslDirectory.appendingPathComponent("InputLeap.pem")
            identity = try await Task.detached(priority: .userInitiated) {
                try ControlTLSIdentity(pemURL: pemURL)
            }.value
            try Task.checkCancellation()
            cachedTLSIdentity = identity
        }
        return try makeControlTLSConfiguration(for: role, identity: identity)
    }

    // 同步后备载入供已运行会话的文件传输复用。
    private func loadTLSIdentity() throws -> ControlTLSIdentity {
        let identity = try ControlTLSIdentity(
            pemURL: sslDirectory.appendingPathComponent("InputLeap.pem")
        )
        cachedTLSIdentity = identity
        return identity
    }

    // 使用缓存身份组装当前角色的 TLS 信任配置。
    private func makeControlTLSConfiguration(
        for role: AppRole,
        identity: ControlTLSIdentity
    ) throws -> ControlTLSConfiguration {
        let requiresPeerAuthentication = role == .client
            || settings.requireClientCertificate
            || (role == .server && fileTransferEnabled)
        let trustedFingerprints: [Data]
        if requiresPeerAuthentication {
            let fileName = role == .client ? "TrustedServers.txt" : "TrustedClients.txt"
            let url = sslDirectory.appendingPathComponent("Fingerprints/\(fileName)")
            let confirmPeerTrust = confirmPeerTrust
            trustedFingerprints = (try? readInputLeapSHA256Fingerprints(at: url)) ?? []
            return try ControlTLSConfiguration(
                identity: identity,
                trustedPeerCertificateSHA256: trustedFingerprints,
                requiresPeerAuthentication: true,
                trustUnrecognizedPeer: { fingerprint in
                    if let existing = try? readInputLeapSHA256Fingerprints(at: url),
                       existing.contains(fingerprint) {
                        return true
                    }
                    return DispatchQueue.main.sync {
                        if let existing = try? readInputLeapSHA256Fingerprints(at: url),
                           existing.contains(fingerprint) {
                            return true
                        }
                        guard confirmPeerTrust(fingerprint) else { return false }
                        do {
                            try trustInputLeapSHA256Fingerprint(fingerprint, at: url)
                            return true
                        } catch {
                            let errorAlert = NSAlert(error: error)
                            errorAlert.runModal()
                            return false
                        }
                    }
                }
            )
        } else {
            trustedFingerprints = []
        }
        return try ControlTLSConfiguration(
            identity: identity,
            trustedPeerCertificateSHA256: trustedFingerprints,
            requiresPeerAuthentication: requiresPeerAuthentication
        )
    }

    private static var defaultInputLeapSSLDirectory: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL")
    }

    private static var defaultFileTransferDirectory: URL {
        FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask).first!
            .appendingPathComponent("InputLeap")
    }

    private static var outgoingFileTransferCacheDirectory: URL {
        FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask).first!
            .appendingPathComponent("InputLeap/Outgoing", isDirectory: true)
    }

    private static var incomingFileTransferCacheDirectory: URL {
        FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask).first!
            .appendingPathComponent("InputLeap/Incoming", isDirectory: true)
    }

    private static func confirmPeerTrust(_ fingerprint: Data) -> Bool {
        let alert = NSAlert()
        let language = UserDefaults.standard.data(forKey: "appSettings")
            .flatMap { try? JSONDecoder().decode(AppSettings.self, from: $0).language } ?? "System Default"
        alert.messageText = AppLocalization.text("Security question", language: language)
        alert.informativeText = "\(AppLocalization.text("The peer's certificate fingerprint is:", language: language))\n\n\(formatInputLeapFingerprint(fingerprint))\n\n\(AppLocalization.text("Trust this peer?", language: language))"
        alert.addButton(withTitle: AppLocalization.text("Trust", language: language))
        alert.addButton(withTitle: AppLocalization.text("Cancel", language: language))
        return alert.runModal() == .alertFirstButtonReturn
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
