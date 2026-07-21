import SwiftUI

struct SettingsView: View {
    @Binding var isPresented: Bool
    @Binding var port: String
    @State private var screenName: String = "mac"
    @State private var enableTLS: Bool = false
    @State private var autoStart: Bool = false

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("InputLeap Settings")
                .font(.title2)
                .bold()
            
            Form {
                Section(header: Text("Network & Port")) {
                    HStack {
                        Text("Port Number:")
                        TextField("24800", text: $port)
                            .textFieldStyle(RoundedBorderTextFieldStyle())
                            .frame(width: 100)
                    }
                }
                
                Section(header: Text("Security")) {
                    Toggle("Enable TLS Encryption", isOn: $enableTLS)
                }

                Section(header: Text("System")) {
                    Toggle("Start InputLeap at login", isOn: $autoStart)
                }
            }
            
            HStack {
                Spacer()
                Button("OK") {
                    isPresented = false
                }
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding()
        .frame(width: 400, height: 260)
    }
}
