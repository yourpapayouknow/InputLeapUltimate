import SwiftUI

struct LogWindowView: View {
    @ObservedObject var model: AppModel
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(spacing: 10) {
            ScrollView([.horizontal, .vertical]) {
                Text(model.logText)
                    .font(.system(.body, design: .monospaced))
                    .textSelection(.enabled)
                    .fixedSize(horizontal: true, vertical: true)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                    .padding(5)
            }
            .background(Color(nsColor: .textBackgroundColor))
            .overlay(Rectangle().stroke(Color(nsColor: .separatorColor)))

            HStack {
                Spacer()
                Button("Clear Log") { model.logText = "" }
                Button("Hide") { dismiss() }
            }
        }
        .padding(10)
        .frame(minWidth: 400, minHeight: 300)
    }
}
