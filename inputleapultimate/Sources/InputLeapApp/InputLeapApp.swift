import SwiftUI
import InputLeapCore

@main
struct InputLeapSwiftApp: App {
    var body: some Scene {
        WindowGroup {
            MainWindowView()
                .frame(minWidth: 700, minHeight: 500)
        }
        .windowStyle(.titleBar)
    }
}
