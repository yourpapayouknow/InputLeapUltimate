import AppKit
import SwiftUI

@main
@MainActor
struct InputLeapSwiftApp: App {
    @StateObject private var model = AppModel()

    var body: some Scene {
        WindowGroup("InputLeap", id: "main") {
            MainWindowView(model: model)
                .environment(\.locale, AppLocalization.locale(for: model.settings.language))
        }
        .windowStyle(.titleBar)
        .windowResizability(.contentSize)
        .commands {
            InputLeapCommands(model: model)
        }

        Window("Log - InputLeap", id: "log") {
            LogWindowView(model: model)
                .environment(\.locale, AppLocalization.locale(for: model.settings.language))
        }
        .defaultSize(width: 800, height: 371)

        MenuBarExtra(
            "InputLeap",
            systemImage: model.runState == .running ? "arrow.left.arrow.right.circle.fill" : "arrow.left.arrow.right.circle",
            isInserted: Binding(
                get: { model.settings.showTrayIcon },
                set: { isInserted in
                    guard model.settings.showTrayIcon != isInserted else { return }
                    var settings = model.settings
                    settings.showTrayIcon = isInserted
                    model.applySettings(settings)
                }
            )
        ) {
            TrayMenu(model: model)
                .environment(\.locale, AppLocalization.locale(for: model.settings.language))
        }
        .menuBarExtraStyle(.menu)
    }
}

private struct InputLeapCommands: Commands {
    @ObservedObject var model: AppModel
    @Environment(\.openWindow) private var openWindow

    var body: some Commands {
        CommandGroup(replacing: .appInfo) {
            Button(AppLocalization.text("About InputLeap...", language: model.settings.language)) {
                model.showAbout = true
                model.showMainWindow()
            }
        }
        CommandGroup(replacing: .appSettings) {
            Button(AppLocalization.text("Change Settings...", language: model.settings.language)) {
                model.showSettings = true
                model.showMainWindow()
            }
            .keyboardShortcut(KeyEquivalent(Character(UnicodeScalar(NSF4FunctionKey)!)), modifiers: [])
        }
        CommandGroup(after: .newItem) {
            Button(AppLocalization.text("Save configuration", language: model.settings.language)) {
                model.saveServerConfiguration()
            }
            .keyboardShortcut("s", modifiers: [.command, .option])
            Divider()
            Toggle(
                AppLocalization.text("Enable file transfers", language: model.settings.language),
                isOn: Binding(
                    get: { model.fileTransferEnabled },
                    set: {
                        model.applyFileTransferSettings(
                            enabled: $0,
                            destination: model.fileTransferDestination
                        )
                    }
                )
            )
            Button(AppLocalization.text("Send File...", language: model.settings.language)) {
                model.chooseAndSendFile()
            }
            .disabled(!model.canSendFile)
            Button(AppLocalization.text("Open Received Files Folder", language: model.settings.language)) {
                model.openReceivedFilesFolder()
            }
        }
        CommandGroup(after: .windowArrangement) {
            Button(AppLocalization.text("Show Log", language: model.settings.language)) {
                openWindow(id: "log")
            }
            .keyboardShortcut(KeyEquivalent(Character(UnicodeScalar(NSF2FunctionKey)!)), modifiers: [])
        }
    }
}

private struct TrayMenu: View {
    @ObservedObject var model: AppModel
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        Button(AppLocalization.text(model.isActive ? "Stop" : "Start", language: model.settings.language)) {
            model.toggleStartStop()
        }
        Button(AppLocalization.text("Show Log", language: model.settings.language)) {
            openWindow(id: "log")
        }
        Divider()
        Button(AppLocalization.text("Hide", language: model.settings.language)) {
            model.hideMainWindow()
        }
        Button(AppLocalization.text("Show", language: model.settings.language)) {
            model.showMainWindow()
        }
        Divider()
        Button(AppLocalization.text("Quit InputLeap", language: model.settings.language)) {
            NSApp.terminate(nil)
        }
    }
}
