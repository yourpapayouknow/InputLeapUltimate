import AppKit
import SwiftUI

struct SettingsDialogView: View {
    @ObservedObject var model: AppModel
    @Binding var isPresented: Bool
    @State private var draft: AppSettings

    init(model: AppModel, isPresented: Binding<Bool>) {
        self.model = model
        _isPresented = isPresented
        _draft = State(initialValue: model.settings)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            GroupBox("General") {
                Grid(alignment: .leading, horizontalSpacing: 8, verticalSpacing: 7) {
                    GridRow {
                        Text("Language:").gridColumnAlignment(.trailing)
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
                Grid(alignment: .leading, horizontalSpacing: 8, verticalSpacing: 7) {
                    GridRow {
                        Text("Port:").gridColumnAlignment(.trailing)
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

            GroupBox("Logging") {
                Grid(alignment: .leading, horizontalSpacing: 8, verticalSpacing: 7) {
                    GridRow {
                        Text("Logging level:").gridColumnAlignment(.trailing)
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
                        HStack(spacing: 8) {
                            TextField("", text: $draft.logFile)
                                .disabled(!draft.logToFile)
                            Button("Browse...") { chooseLogFile() }
                                .disabled(!draft.logToFile)
                        }
                    }
                }
                .padding(4)
            }

            HStack {
                Spacer()
                Button("Cancel") { isPresented = false }
                Button("OK") {
                    draft.port = min(max(draft.port, 0), 65_535)
                    model.applySettings(draft)
                    isPresented = false
                }
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding(12)
        .frame(width: 400)
        .environment(\.locale, AppLocalization.locale(for: draft.language))
    }

    private func chooseLogFile() {
        let panel = NSSavePanel()
        panel.title = AppLocalization.text("Save log file to...", language: draft.language)
        panel.nameFieldStringValue = draft.logFile.isEmpty ? "input-leap.log" : URL(fileURLWithPath: draft.logFile).lastPathComponent
        guard panel.runModal() == .OK, let url = panel.url else { return }
        draft.logFile = url.path
    }
}
