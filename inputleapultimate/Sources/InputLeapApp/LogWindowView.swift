import SwiftUI

struct LogWindowView: View {
    @Binding var isPresented: Bool
    @Binding var logText: String

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Log Output")
                .font(.headline)
            
            TextEditor(text: $logText)
                .font(.system(size: 11, design: .monospaced))
                .frame(minWidth: 500, minHeight: 300)
                .overlay(RoundedRectangle(cornerRadius: 4).stroke(Color.gray.opacity(0.3)))
            
            HStack {
                Button("Clear") {
                    logText = ""
                }
                Spacer()
                Button("Close") {
                    isPresented = false
                }
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding(12)
        .frame(width: 540, height: 380)
    }
}
