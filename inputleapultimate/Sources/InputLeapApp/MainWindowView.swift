import SwiftUI
import InputLeapCore

public enum OperationMode {
    case server
    case client
}

struct MainWindowView: View {
    @State private var mode: OperationMode = .server
    @State private var serverIP: String = "127.0.0.1"
    @State private var serverPort: String = "24800"
    @State private var clientName: String = "mac"
    @State private var isAutoConfigEnabled: Bool = false
    @State private var isRunning: Bool = false
    @State private var statusText: String = "InputLeap is stopped"
    @State private var logConsole: String = "[System] InputLeap Swift Native App Initialized.\n"
    @State private var showSettings: Bool = false
    @State private var showAbout: Bool = false

    private let serverEngine = ServerSession()
    private let clientEngine = ClientSession()

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            // Mode Selection Block
            VStack(alignment: .leading, spacing: 12) {
                // Server Mode Option
                HStack(alignment: .top) {
                    RadioButton(isSelected: mode == .server) {
                        mode = .server
                    }
                    VStack(alignment: .leading, spacing: 8) {
                        Text("Server (share this computer's mouse and keyboard)")
                            .font(.headline)
                        
                        if mode == .server {
                            VStack(alignment: .leading, spacing: 6) {
                                Text("IP addresses: 127.0.0.1, 192.168.1.x")
                                    .font(.subheadline)
                                    .foregroundColor(.secondary)
                                
                                HStack {
                                    Button("Configure Server...") {
                                        appendLog("Configure Server Grid Opened")
                                    }
                                    Spacer()
                                }
                                
                                // Screen Grid Visualizer (5x3 Representation)
                                ScreenGridPreviewView()
                                    .frame(height: 120)
                            }
                            .padding(.leading, 8)
                        }
                    }
                }
                
                Divider()
                
                // Client Mode Option
                HStack(alignment: .top) {
                    RadioButton(isSelected: mode == .client) {
                        mode = .client
                    }
                    VStack(alignment: .leading, spacing: 8) {
                        Text("Client (use another computer's mouse and keyboard)")
                            .font(.headline)
                        
                        if mode == .client {
                            VStack(alignment: .leading, spacing: 8) {
                                HStack {
                                    Text("Server IP:")
                                    TextField("127.0.0.1", text: $serverIP)
                                        .textFieldStyle(RoundedBorderTextFieldStyle())
                                        .frame(width: 160)
                                    
                                    Toggle("Auto config", isOn: $isAutoConfigEnabled)
                                        .padding(.leading, 12)
                                }
                                
                                HStack {
                                    Text("Screen Name:")
                                    TextField("mac", text: $clientName)
                                        .textFieldStyle(RoundedBorderTextFieldStyle())
                                        .frame(width: 160)
                                }
                            }
                            .padding(.leading, 8)
                        }
                    }
                }
            }
            .padding()
            .background(Color(NSColor.controlBackgroundColor))
            .cornerRadius(8)
            
            // Status & Log Section
            VStack(alignment: .leading, spacing: 6) {
                HStack {
                    Circle()
                        .fill(isRunning ? Color.green : Color.red)
                        .frame(width: 10, height: 10)
                    Text(statusText)
                        .font(.subheadline)
                        .bold()
                }
                
                TextEditor(text: .constant(logConsole))
                    .font(.system(.caption, design: .monospaced))
                    .frame(height: 100)
                    .overlay(RoundedRectangle(cornerRadius: 4).stroke(Color.gray.opacity(0.3)))
            }
            
            // Bottom Action Bar
            HStack {
                Button(action: toggleRunning) {
                    Text(isRunning ? "Stop" : "Start")
                        .frame(minWidth: 80)
                }
                .keyboardShortcut(.defaultAction)
                
                Button("Reload") {
                    appendLog("Configuration reloaded.")
                }
                
                Spacer()
                
                Button("Settings") {
                    showSettings = true
                }
                
                Button("About") {
                    showAbout = true
                }
            }
        }
        .padding()
        .sheet(isPresented: $showSettings) {
            SettingsView(isPresented: $showSettings, port: $serverPort)
        }
        .sheet(isPresented: $showAbout) {
            AboutView(isPresented: $showAbout)
        }
    }

    private func toggleRunning() {
        if isRunning {
            isRunning = false
            statusText = "InputLeap is stopped"
            if mode == .server {
                serverEngine.stop()
            } else {
                clientEngine.disconnect()
            }
            appendLog("Engine stopped.")
        } else {
            isRunning = true
            statusText = "InputLeap is running"
            if mode == .server {
                let p = UInt16(serverPort) ?? 24800
                do {
                    try serverEngine.start(port: p)
                    appendLog("Server started listening on port \(p).")
                } catch {
                    appendLog("Server start error: \(error)")
                }
            } else {
                let p = UInt16(serverPort) ?? 24800
                clientEngine.connect(host: serverIP, port: p)
                appendLog("Client connecting to \(serverIP):\(p)...")
            }
        }
    }

    private func appendLog(_ text: String) {
        logConsole += "[\(DateFormatter.localizedString(from: Date(), dateStyle: .none, timeStyle: .medium))] \(text)\n"
    }
}

struct RadioButton: View {
    let isSelected: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            ZStack {
                Circle()
                    .stroke(Color.gray, lineWidth: 1.5)
                    .frame(width: 16, height: 16)
                if isSelected {
                    Circle()
                        .fill(Color.accentColor)
                        .frame(width: 8, height: 8)
                }
            }
        }
        .buttonStyle(PlainButtonStyle())
    }
}

struct ScreenGridPreviewView: View {
    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 6)
                .fill(Color(NSColor.windowBackgroundColor))
                .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.gray.opacity(0.4), lineWidth: 1))
            
            HStack(spacing: 16) {
                VStack {
                    Image(systemName: "desktopcomputer")
                        .font(.largeTitle)
                        .foregroundColor(.accentColor)
                    Text("Server (mac)")
                        .font(.caption)
                }
                .padding(8)
                .background(Color.accentColor.opacity(0.1))
                .cornerRadius(6)

                VStack {
                    Image(systemName: "laptopcomputer")
                        .font(.largeTitle)
                        .foregroundColor(.secondary)
                    Text("Client 1")
                        .font(.caption)
                }
                .padding(8)
                .background(Color.gray.opacity(0.1))
                .cornerRadius(6)
            }
        }
    }
}
