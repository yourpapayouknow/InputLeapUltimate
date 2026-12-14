import AppKit
import SwiftUI

@main
@MainActor
struct InputLeapSwiftApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @StateObject private var model = AppModel()

    var body: some Scene {
        Window("InputLeap", id: "main") {
            MainWindowView(model: model)
                .environment(\.locale, AppLocalization.locale(for: model.settings.language))
                .glassWindowChrome()
        }
        .defaultSize(width: 480, height: 407)
        .commands {
            InputLeapCommands(model: model)
        }

        Window("Log - InputLeap", id: "log") {
            LogWindowView(model: model)
                .environment(\.locale, AppLocalization.locale(for: model.settings.language))
                .glassWindowChrome()
        }
        .defaultSize(width: 800, height: 371)

        MenuBarExtra(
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
        } label: {
            Image(nsImage: TrayIcon.image)
                .accessibilityLabel("InputLeap")
        }
        .menuBarExtraStyle(.menu)
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NotificationCenter.default.addObserver(
            self,
            selector: #selector(windowWillClose(_:)),
            name: NSWindow.willCloseNotification,
            object: nil
        )
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        false
    }

    func applicationDidHide(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
    }

    @objc private func windowWillClose(_ notification: Notification) {
        guard let window = notification.object as? NSWindow,
              window.title == "InputLeap" else { return }
        NSApp.setActivationPolicy(.accessory)
        NSApp.hide(nil)
    }
}

@MainActor
private enum TrayIcon {
    static let image: NSImage = {
        if let url = AppResources.bundle.url(forResource: "TrayIcon", withExtension: "png"),
           let image = NSImage(contentsOf: url) {
            image.size = NSSize(width: 18, height: 18)
            image.isTemplate = true
            return image
        }
        let fallback = NSImage(
            systemSymbolName: "arrow.left.arrow.right.circle",
            accessibilityDescription: "InputLeap"
        )!
        fallback.isTemplate = true
        return fallback
    }()
}

private struct InputLeapCommands: Commands {
    @ObservedObject var model: AppModel
    @Environment(\.openWindow) private var openWindow

    var body: some Commands {
        CommandGroup(replacing: .appInfo) {
            Button(AppLocalization.text("About InputLeap...", language: model.settings.language)) {
                openWindow(id: "main")
                model.showMainWindow()
                model.showAbout = true
            }
        }
        CommandGroup(replacing: .appSettings) {
            Button(AppLocalization.text("Change Settings...", language: model.settings.language)) {
                openWindow(id: "main")
                model.showMainWindow()
                model.showSettings = true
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
            openWindow(id: "main")
            model.showMainWindow()
        }
        Divider()
        Button(AppLocalization.text("Quit InputLeap", language: model.settings.language)) {
            NSApp.terminate(nil)
        }
    }
}
