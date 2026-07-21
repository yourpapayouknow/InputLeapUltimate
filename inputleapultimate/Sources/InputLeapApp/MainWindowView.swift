import SwiftUI
import InputLeapCore

enum ServerConfigType {
    case internalConfig
    case externalConfig
}

struct RadioButton: View {
    let isSelected: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            ZStack {
                Circle()
                    .stroke(Color.gray, lineWidth: 1.5)
                    .frame(width: 14, height: 14)
                if isSelected {
                    Circle()
                        .fill(Color.accentColor)
                        .frame(width: 7, height: 7)
                }
            }
        }
        .buttonStyle(PlainButtonStyle())
    }
}

struct MainWindowView: View {
    // Mode Selection (Server or Client checked)
    @State private var isServerSelected: Bool = true
    @State private var isClientSelected: Bool = false

    // Server Group state
    @State private var ipAddresses: String = "127.0.0.1, 10.1.1.1"
    @State private var serverConfigType: ServerConfigType = .internalConfig
    @State private var configFile: String = ""

    // Client Group state
    @State private var screenName: String = Host.current().localizedName ?? "bogon"
    @State private var serverIP: String = ""
    @State private var isAutoConfig: Bool = false
    @State private var selectedDiscoveredServer: String = "Select Server..."

    // SSL Fingerprint state
    @State private var sslFingerprint: String = "4A:91:BC:02:88:FF:19:3C:A1:00:88:21"
    @State private var showFingerprintDetails: Bool = false

    // Engine & Status state
    @State private var isRunning: Bool = false
    @State private var statusText: String = "Ready"
    @State private var showServerConfigDialog: Bool = false
    @State private var showSettingsDialog: Bool = false
    @State private var showAboutDialog: Bool = false
    @State private var showLogWindow: Bool = false
    @State private var logText: String = "[System] InputLeap 1.6.0 initialized.\n"

    private let serverEngine = ServerSession()
    private let clientEngine = ClientSession()

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            // GroupBox 1: Server
            GroupBox(label:
                Toggle(isOn: Binding(
                    get: { isServerSelected },
                    set: { newValue in
                        isServerSelected = newValue
                        if newValue { isClientSelected = false }
                    }
                )) {
                    Text("Server (share this computer's mouse and keyboard):")
                        .font(.system(size: 13, weight: .bold))
                }
            ) {
                VStack(alignment: .leading, spacing: 8) {
                    HStack(spacing: 8) {
                        Text("IP addresses:")
                            .foregroundColor(.secondary)
                            .frame(width: 90, alignment: .leading)
                        Text(ipAddresses)
                            .font(.system(size: 12, design: .monospaced))
                    }
                    
                    VStack(alignment: .leading, spacing: 6) {
                        HStack {
                            RadioButton(isSelected: serverConfigType == .internalConfig) {
                                serverConfigType = .internalConfig
                            }
                            Text("Configure interactively:")
                        }
                        
                        HStack {
                            Spacer().frame(width: 20)
                            Button("Configure Server...") {
                                showServerConfigDialog = true
                            }
                            .disabled(serverConfigType != .internalConfig || !isServerSelected)
                        }
                        
                        HStack {
                            RadioButton(isSelected: serverConfigType == .externalConfig) {
                                serverConfigType = .externalConfig
                            }
                            Text("Use existing configuration:")
                        }
                        
                        HStack(spacing: 8) {
                            Spacer().frame(width: 12)
                            Text("Configuration file:")
                                .foregroundColor(.secondary)
                            TextField("", text: $configFile)
                                .textFieldStyle(RoundedBorderTextFieldStyle())
                                .disabled(serverConfigType != .externalConfig || !isServerSelected)
                            Button("Browse...") {
                                // Browse dialog
                            }
                            .disabled(serverConfigType != .externalConfig || !isServerSelected)
                        }
                    }
                    .padding(.leading, 8)
                }
                .padding(6)
                .disabled(!isServerSelected)
            }

            // GroupBox 2: Client
            GroupBox(label:
                Toggle(isOn: Binding(
                    get: { isClientSelected },
                    set: { newValue in
                        isClientSelected = newValue
                        if newValue { isServerSelected = false }
                    }
                )) {
                    Text("Client (use another computer's mouse and keyboard):")
                        .font(.system(size: 13, weight: .bold))
                }
            ) {
                VStack(alignment: .leading, spacing: 8) {
                    HStack(spacing: 8) {
                        Text("Screen name:")
                            .foregroundColor(.secondary)
                            .frame(width: 90, alignment: .leading)
                        Text(screenName)
                            .bold()
                    }

                    HStack(spacing: 8) {
                        Text("Server IP:")
                            .foregroundColor(.secondary)
                            .frame(width: 90, alignment: .leading)
                        TextField("", text: $serverIP)
                            .textFieldStyle(RoundedBorderTextFieldStyle())
                            .disabled(isAutoConfig || !isClientSelected)
                    }

                    HStack(spacing: 8) {
                        Toggle("Auto config", isOn: $isAutoConfig)
                            .disabled(!isClientSelected)
                        
                        Spacer()
                        
                        Picker("", selection: $selectedDiscoveredServer) {
                            Text("Select Server...").tag("Select Server...")
                            Text("bogon (10.1.1.1)").tag("bogon (10.1.1.1)")
                        }
                        .pickerStyle(MenuPickerStyle())
                        .disabled(!isAutoConfig || !isClientSelected)
                        .frame(width: 160)
                    }
                }
                .padding(6)
                .disabled(!isClientSelected)
            }

            // SSL Fingerprint Section
            VStack(alignment: .leading, spacing: 4) {
                HStack {
                    Text("SSL Fingerprint:")
                        .font(.system(size: 11))
                        .foregroundColor(.secondary)
                    Text(sslFingerprint)
                        .font(.system(size: 11, design: .monospaced))
                    
                    Button(action: {
                        withAnimation {
                            showFingerprintDetails.toggle()
                        }
                    }) {
                        Image(systemName: showFingerprintDetails ? "chevron.up" : "chevron.down")
                            .font(.system(size: 10))
                    }
                    .buttonStyle(PlainButtonStyle())
                }

                if showFingerprintDetails {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("SHA256:")
                            .font(.system(size: 10, weight: .bold))
                        Text(sslFingerprint + ":89:AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88")
                            .font(.system(size: 10, design: .monospaced))
                            .textSelection(.enabled)
                        
                        Text("SHA1 (deprecated, compare to old clients and servers only):")
                            .font(.system(size: 10, weight: .bold))
                            .padding(.top, 2)
                        Text("11:22:33:44:55:66:77:88:99:00:AA:BB:CC:DD:EE:FF")
                            .font(.system(size: 10, design: .monospaced))
                            .textSelection(.enabled)
                    }
                    .padding(8)
                    .background(Color(NSColor.textBackgroundColor))
                    .cornerRadius(4)
                    .overlay(RoundedRectangle(cornerRadius: 4).stroke(Color.gray.opacity(0.3)))
                }
            }

            // Bottom Bar
            HStack {
                Image(systemName: "lock.fill")
                    .foregroundColor(.gray)
                    .font(.system(size: 12))
                
                Text(statusText)
                    .font(.system(size: 12))
                
                Spacer()
                
                Button("Reload") {
                    appendLog("Reloading configuration...")
                }
                .disabled(!isRunning)
                
                Button(isRunning ? "Stop" : "Start") {
                    toggleStartStop()
                }
                .keyboardShortcut(.defaultAction)
            }
            .padding(.top, 4)
        }
        .padding(14)
        .frame(width: 480)
        .sheet(isPresented: $showServerConfigDialog) {
            ServerConfigDialogView(isPresented: $showServerConfigDialog)
        }
        .sheet(isPresented: $showSettingsDialog) {
            SettingsDialogView(isPresented: $showSettingsDialog)
        }
        .sheet(isPresented: $showAboutDialog) {
            AboutDialogView(isPresented: $showAboutDialog)
        }
        .sheet(isPresented: $showLogWindow) {
            LogWindowView(isPresented: $showLogWindow, logText: $logText)
        }
        .toolbar {
            ToolbarItem(placement: .automatic) {
                Menu {
                    Button("Change Settings...") { showSettingsDialog = true }
                    Button("Show Log") { showLogWindow = true }
                    Divider()
                    Button("About InputLeap...") { showAboutDialog = true }
                } label: {
                    Image(systemName: "gear")
                }
            }
        }
    }

    private func toggleStartStop() {
        if isRunning {
            isRunning = false
            statusText = "Ready"
            if isServerSelected {
                serverEngine.stop()
            } else {
                clientEngine.disconnect()
            }
            appendLog("InputLeap stopped.")
        } else {
            isRunning = true
            statusText = "InputLeap is running"
            if isServerSelected {
                do {
                    try serverEngine.start(port: 24800)
                    appendLog("InputLeap server started on port 24800.")
                } catch {
                    appendLog("Failed to start server: \(error)")
                }
            } else {
                clientEngine.connect(host: serverIP.isEmpty ? "127.0.0.1" : serverIP, port: 24800)
                appendLog("InputLeap client connecting to \(serverIP)...")
            }
        }
    }

    private func appendLog(_ msg: String) {
        logText += "[\(DateFormatter.localizedString(from: Date(), dateStyle: .none, timeStyle: .medium))] \(msg)\n"
    }
}
