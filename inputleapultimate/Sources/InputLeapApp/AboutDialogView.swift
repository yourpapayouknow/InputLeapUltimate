import SwiftUI

struct AboutDialogView: View {
    @Binding var isPresented: Bool

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: "circle.grid.cross")
                .font(.system(size: 48))
                .foregroundColor(.accentColor)
            
            Text("InputLeap")
                .font(.title)
                .bold()
            
            Text("Version 1.6.0-git (Swift Native)")
                .font(.subheadline)
                .foregroundColor(.secondary)
            
            Text("Copyright © 2026 InputLeap Contributors\nCopyright © 2012-2016 Symless Ltd.\nCopyright © 2008-2014 Nick Bolton")
                .font(.caption)
                .multilineTextAlignment(.center)
                .foregroundColor(.secondary)
            
            Button("OK") {
                isPresented = false
            }
            .keyboardShortcut(.defaultAction)
            .padding(.top, 8)
        }
        .padding(16)
        .frame(width: 360, height: 230)
    }
}
