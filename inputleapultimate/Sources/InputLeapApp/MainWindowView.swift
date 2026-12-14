import AppKit
import SwiftUI

private struct NativeRadioButton<Value: Hashable>: NSViewRepresentable {
    @Environment(\.locale) private var locale
    let title: String
    @Binding var selection: Value
    let value: Value

    func makeCoordinator() -> Coordinator { Coordinator(self) }

    func makeNSView(context: Context) -> NSButton {
        let button = NSButton(radioButtonWithTitle: AppLocalization.text(title, locale: locale), target: context.coordinator, action: #selector(Coordinator.select))
        return button
    }

    func updateNSView(_ button: NSButton, context: Context) {
        context.coordinator.parent = self
        button.title = AppLocalization.text(title, locale: locale)
        button.state = selection == value ? .on : .off
    }

    @MainActor
    final class Coordinator: NSObject {
        var parent: NativeRadioButton

        init(_ parent: NativeRadioButton) {
            self.parent = parent
        }

        @objc func select() {
            parent.selection = parent.value
        }
    }
}

struct MainWindowView: View {
    @ObservedObject var model: AppModel

    private var serverSelected: Binding<Bool> {
        Binding(
            get: { model.role == .server },
            set: {
                model.role = $0 ? .server : .client
                model.persistMainSettings()
            }
        )
    }

    private var clientSelected: Binding<Bool> {
        Binding(
            get: { model.role == .client },
            set: {
                model.role = $0 ? .client : .server
                model.persistMainSettings()
            }
        )
    }

    private var configType: Binding<ServerConfigType> {
        Binding(
            get: { model.serverConfigType },
            set: {
                model.serverConfigType = $0
                model.persistMainSettings()
            }
        )
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            serverGroup
            clientGroup
            fingerprintSection
            bottomBar
        }
        .padding(10)
        .frame(width: 480)
        .fixedSize(horizontal: false, vertical: true)
        .sheet(isPresented: $model.showServerConfig) {
            ServerConfigDialogView(model: model, isPresented: $model.showServerConfig)
        }
        .sheet(isPresented: $model.showSettings) {
            SettingsDialogView(model: model, isPresented: $model.showSettings)
        }
        .sheet(isPresented: $model.showAbout) {
            AboutDialogView(isPresented: $model.showAbout)
        }
        .alert(
            "InputLeap",
            isPresented: Binding(
                get: { model.alertMessage != nil },
                set: { if !$0 { model.alertMessage = nil } }
            )
        ) {
            Button("OK") { model.alertMessage = nil }
        } message: {
            Text(AppLocalization.text(model.alertMessage ?? "", language: model.settings.language))
        }
    }

    private var serverGroup: some View {
        GroupBox {
            VStack(alignment: .leading, spacing: 4) {
                HStack(alignment: .firstTextBaseline, spacing: 6) {
                    Text("IP addresses:")
                    Text(model.ipAddresses)
                        .textSelection(.enabled)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }

                NativeRadioButton(title: "Configure interactively:", selection: configType, value: .internalConfig)
                Button("Configure Server...") {
                    model.showServerConfig = true
                }
                .disabled(model.serverConfigType != .internalConfig)
                .glassButtonStyle()
                .padding(.leading, 22)

                NativeRadioButton(title: "Use existing configuration:", selection: configType, value: .externalConfig)
                HStack(spacing: 6) {
                    Text("Configuration file:")
                    TextField("", text: $model.configFile)
                        .disabled(model.serverConfigType != .externalConfig)
                    Button("Browse...") {
                        model.chooseConfigFile()
                    }
                    .disabled(model.serverConfigType != .externalConfig)
                    .glassButtonStyle()
                }
                .padding(.leading, 22)
            }
            .padding(4)
            .disabled(model.role != .server)
        } label: {
            Toggle("Server (share this computer's mouse and keyboard):", isOn: serverSelected)
                .toggleStyle(.checkbox)
        }
        .groupBoxStyle(GlassGroupBoxStyle())
    }

    private var clientGroup: some View {
        GroupBox {
            Grid(alignment: .leading, horizontalSpacing: 6, verticalSpacing: 4) {
                GridRow {
                    Text("Screen name:")
                    Text(model.settings.screenName)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                GridRow {
                    Text("Server IP:")
                    TextField("", text: $model.serverIP)
                        .disabled(model.autoConfig)
                        .onSubmit { model.persistMainSettings() }
                }
                GridRow {
                    Toggle("Auto config", isOn: $model.autoConfig)
                        .toggleStyle(.checkbox)
                        .onChange(of: model.autoConfig) { _ in model.persistMainSettings() }
                    if model.autoConfig {
                        Picker("", selection: $model.serverIP) {
                            if model.discoveredServers.isEmpty {
                                Text("No servers found").tag("")
                            } else {
                                ForEach(model.discoveredServers, id: \.self) { Text($0).tag($0) }
                            }
                        }
                        .labelsHidden()
                        .frame(minWidth: 120, alignment: .leading)
                    } else {
                        Color.clear.frame(height: 1)
                    }
                }
            }
            .padding(4)
            .disabled(model.role != .client)
        } label: {
            Toggle("Client (use another computer's mouse and keyboard):", isOn: clientSelected)
                .toggleStyle(.checkbox)
        }
        .groupBoxStyle(GlassGroupBoxStyle())
    }

    private var fingerprintSection: some View {
        GlassCard(cornerRadius: 14) {
            DisclosureGroup {
                Grid(alignment: .leading, horizontalSpacing: 6, verticalSpacing: 4) {
                    GridRow {
                        Text("SHA256:")
                        Text(model.sslFingerprint)
                            .font(.system(.body, design: .monospaced))
                            .textSelection(.enabled)
                    }
                    GridRow {
                        Text("SHA1 (deprecated, compare to old clients and servers only):")
                            .gridCellColumns(2)
                    }
                }
                .padding(6)
                .frame(maxWidth: .infinity, alignment: .leading)
            } label: {
                HStack(spacing: 4) {
                    Text("SSL Fingerprint:")
                    Text(model.sslFingerprint)
                        .font(.system(.body, design: .monospaced))
                        .lineLimit(1)
                }
            }
            .padding(10)
        }
        .disabled(model.sslFingerprint.isEmpty)
    }

    private var bottomBar: some View {
        HStack(spacing: 6) {
            if model.runState == .running && model.controlChannelEncrypted {
                Image(systemName: "lock.fill")
                    .accessibilityLabel("Secure connection")
            }
            Text(AppLocalization.text(model.statusText, language: model.settings.language))
            Spacer()
            Button("Reload") {
                model.reload()
            }
            .disabled(!model.isActive)
            .glassButtonStyle()
            Button(AppLocalization.text(model.isActive ? "Stop" : "Start", language: model.settings.language)) {
                model.toggleStartStop()
            }
            .glassButtonStyle(prominent: !model.isActive)
        }
    }
}
