import SwiftUI

struct LogWindowView: View {
    @ObservedObject var model: AppModel
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(spacing: 10) {
            GlassCard(cornerRadius: 12) {
                ScrollView([.horizontal, .vertical]) {
                    Text(model.logText)
                        .font(.system(.body, design: .monospaced))
                        .textSelection(.enabled)
                        .fixedSize(horizontal: true, vertical: true)
                        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                        .padding(6)
                }
            }

            HStack {
                Spacer()
                Button("Clear Log") { model.logText = "" }
                    .glassButtonStyle()
                Button("Hide") { dismiss() }
                    .glassButtonStyle()
            }
        }
        .padding(10)
        .frame(minWidth: 400, minHeight: 300)
    }
}
