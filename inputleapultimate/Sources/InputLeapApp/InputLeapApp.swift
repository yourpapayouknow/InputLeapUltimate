import AppKit
import SwiftUI

@main
@MainActor
struct InputLeapSwiftApp: App {
    @StateObject private var model = AppModel()

    var body: some Scene {
        WindowGroup("InputLeap", id: "main") {
            MainWindowView(model: model)
        }
        .windowStyle(.titleBar)
        .windowResizability(.contentSize)
        .commands {
            InputLeapCommands(model: model)
        }

        Window("Log - InputLeap", id: "log") {
            LogWindowView(model: model)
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
        }
        .menuBarExtraStyle(.menu)
    }
}

private struct InputLeapCommands: Commands {
    @ObservedObject var model: AppModel
    @Environment(\.openWindow) private var openWindow

    var body: some Commands {
        CommandGroup(replacing: .appInfo) {
            Button("About InputLeap...") {
                model.showAbout = true
                model.showMainWindow()
            }
        }
        CommandGroup(replacing: .appSettings) {
            Button("Change Settings...") {
                model.showSettings = true
                model.showMainWindow()
            }
            .keyboardShortcut(KeyEquivalent(Character(UnicodeScalar(NSF4FunctionKey)!)), modifiers: [])
        }
        CommandGroup(after: .newItem) {
            Button("Save configuration") {
                model.saveServerConfiguration()
            }
            .keyboardShortcut("s", modifiers: [.command, .option])
        }
        CommandGroup(after: .windowArrangement) {
            Button("Show Log") {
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
        Button(model.isActive ? "Stop" : "Start") {
            model.toggleStartStop()
        }
        Button("Show Log") {
            openWindow(id: "log")
        }
        Divider()
        Button("Hide") {
            model.hideMainWindow()
        }
        Button("Show") {
            model.showMainWindow()
        }
        Divider()
        Button("Quit InputLeap") {
            NSApp.terminate(nil)
        }
    }
}
