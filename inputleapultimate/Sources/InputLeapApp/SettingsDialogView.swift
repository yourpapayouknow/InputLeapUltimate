import AppKit
import SwiftUI

struct SettingsDialogView: View {
    @ObservedObject var model: AppModel
    @Binding var isPresented: Bool
    @State private var draft: AppSettings
    @State private var fileTransferEnabled: Bool
    @State private var fileTransferDestination: String

    init(model: AppModel, isPresented: Binding<Bool>) {
        self.model = model
        _isPresented = isPresented
        _draft = State(initialValue: model.settings)
        _fileTransferEnabled = State(initialValue: model.fileTransferEnabled)
        _fileTransferDestination = State(initialValue: model.fileTransferDestination)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            GroupBox("General") {
                Grid(alignment: .leading, horizontalSpacing: 6, verticalSpacing: 4) {
                    GridRow {
                        Text("Language:")
                        Picker("", selection: $draft.language) {
                            Text("System Default").tag("System Default")
                            Text("English").tag("English")
                            Text("简体中文").tag("简体中文")
                        }
                        .labelsHidden()
                    }
                    GridRow {
                        Text("Screen name:")
                        TextField("", text: $draft.screenName)
                    }
                    GridRow {
                        Toggle("Minimize to System Tray", isOn: $draft.minimizeToTray)
                            .toggleStyle(.checkbox)
                            .gridCellColumns(2)
                    }
                    GridRow {
                        Toggle("Hide on startup", isOn: $draft.hideOnStartup)
                            .toggleStyle(.checkbox)
                            .gridCellColumns(2)
                    }
                    GridRow {
                        Toggle("Show Tray Icon upon App Start", isOn: $draft.showTrayIcon)
                            .toggleStyle(.checkbox)
                            .gridCellColumns(2)
                    }
                }
                .padding(4)
            }

            GroupBox("Networking") {
                Grid(alignment: .leading, horizontalSpacing: 6, verticalSpacing: 4) {
                    GridRow {
                        Text("Port:")
                        TextField("", value: $draft.port, format: .number)
                    }
                    GridRow {
                        Text("Address:")
                        TextField("", text: $draft.networkAddress)
                    }
                    GridRow {
                        Toggle("Enable SSL", isOn: $draft.enableTLS)
                            .toggleStyle(.checkbox)
                            .gridCellColumns(2)
                    }
                    GridRow {
                        Toggle("Require client certificate", isOn: $draft.requireClientCertificate)
                            .toggleStyle(.checkbox)
                            .gridCellColumns(2)
                    }
                }
                .padding(4)
            }

            GroupBox("File Transfer") {
                Grid(alignment: .leading, horizontalSpacing: 6, verticalSpacing: 4) {
                    GridRow {
                        Toggle("Enable file transfers", isOn: $fileTransferEnabled)
                            .toggleStyle(.checkbox)
                            .gridCellColumns(2)
                    }
                    GridRow {
                        Text("Received files:")
                        HStack(spacing: 6) {
                            TextField("", text: $fileTransferDestination)
                            Button("Browse...") { chooseFileTransferFolder() }
                                .glassButtonStyle()
                        }
                    }
                }
                .padding(4)
            }

            GroupBox("Logging") {
                Grid(alignment: .leading, horizontalSpacing: 6, verticalSpacing: 4) {
                    GridRow {
                        Text("Logging level:")
                        Picker("", selection: $draft.logLevel) {
                            ForEach(["Error", "Warning", "Note", "Info", "Debug", "Debug1", "Debug2"], id: \.self) {
                                Text(AppLocalization.text($0, language: draft.language)).tag($0)
                            }
                        }
                        .labelsHidden()
                    }
                    GridRow {
                        Toggle("Log to file:", isOn: $draft.logToFile)
                            .toggleStyle(.checkbox)
                        HStack(spacing: 6) {
                            TextField("", text: $draft.logFile)
                                .disabled(!draft.logToFile)
                            Button("Browse...") { chooseLogFile() }
                                .disabled(!draft.logToFile)
                                .glassButtonStyle()
                        }
                    }
                }
                .padding(4)
            }

            HStack(spacing: 6) {
                Spacer()
                Button("Cancel") { isPresented = false }
                    .glassButtonStyle()
                Button("OK") {
                    draft.port = min(max(draft.port, 0), 65_535)
                    model.applySettings(draft)
                    model.applyFileTransferSettings(
                        enabled: fileTransferEnabled,
                        destination: fileTransferDestination
                    )
                    isPresented = false
                }
                .keyboardShortcut(.defaultAction)
                .glassButtonStyle(prominent: true)
            }
        }
        .padding(10)
        .frame(width: 400)
        .environment(\.locale, AppLocalization.locale(for: draft.language))
        .groupBoxStyle(GlassGroupBoxStyle())
    }

    private func chooseLogFile() {
        let panel = NSSavePanel()
        panel.title = AppLocalization.text("Save log file to...", language: draft.language)
        panel.nameFieldStringValue = draft.logFile.isEmpty ? "input-leap.log" : URL(fileURLWithPath: draft.logFile).lastPathComponent
        guard panel.runModal() == .OK, let url = panel.url else { return }
        draft.logFile = url.path
    }

    private func chooseFileTransferFolder() {
        let panel = NSOpenPanel()
        panel.title = AppLocalization.text("Choose received files folder", language: draft.language)
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.canCreateDirectories = true
        panel.allowsMultipleSelection = false
        panel.directoryURL = URL(fileURLWithPath: (fileTransferDestination as NSString).expandingTildeInPath)
        guard panel.runModal() == .OK, let url = panel.url else { return }
        fileTransferDestination = url.path
    }
}
