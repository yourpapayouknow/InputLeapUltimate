import SwiftUI

struct AboutView: View {
    @Binding var isPresented: Bool

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: "arrow.triangle.2.circlepath.circle.fill")
                .resizable()
                .frame(width: 56, height: 56)
                .foregroundColor(.accentColor)
            
            Text("InputLeap Swift Native")
                .font(.title2)
                .bold()
            
            Text("Version 1.6.0 (macOS Native Build)")
                .font(.subheadline)
                .foregroundColor(.secondary)
            
            Text("Open-source KVM switch for sharing keyboard, mouse, and clipboard over Network & QUIC.")
                .font(.caption)
                .multilineTextAlignment(.center)
                .padding(.horizontal)
            
            Button("Close") {
                isPresented = false
            }
            .keyboardShortcut(.defaultAction)
            .padding(.top, 8)
        }
        .padding()
        .frame(width: 340, height: 220)
    }
}
