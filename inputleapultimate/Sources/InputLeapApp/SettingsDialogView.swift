import SwiftUI

struct SettingsDialogView: View {
    @Binding var isPresented: Bool

    @State private var language: String = "System Default"
    @State private var screenName: String = Host.current().localizedName ?? "bogon"
    @State private var port: String = "24800"
    @State private var enableTLS: Bool = true
    @State private var logLevel: String = "Info"
    @State private var logFile: String = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Settings")
                .font(.headline)

            // General Group
            GroupBox(label: Text("General").bold()) {
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text("Language:")
                            .frame(width: 90, alignment: .leading)
                        Picker("", selection: $language) {
                            Text("System Default").tag("System Default")
                            Text("English").tag("English")
                            Text("简体中文").tag("简体中文")
                        }
                        .pickerStyle(MenuPickerStyle())
                    }

                    HStack {
                        Text("Screen name:")
                            .frame(width: 90, alignment: .leading)
                        TextField("", text: $screenName)
                            .textFieldStyle(RoundedBorderTextFieldStyle())
                    }

                    HStack {
                        Text("Port:")
                            .frame(width: 90, alignment: .leading)
                        TextField("24800", text: $port)
                            .textFieldStyle(RoundedBorderTextFieldStyle())
                            .frame(width: 100)
                    }

                    Toggle("Enable TLS Encryption", isOn: $enableTLS)
                        .padding(.top, 2)
                }
                .padding(6)
            }

            // Logging Group
            GroupBox(label: Text("Logging").bold()) {
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text("Logging level:")
                            .frame(width: 90, alignment: .leading)
                        Picker("", selection: $logLevel) {
                            Text("Error").tag("Error")
                            Text("Warning").tag("Warning")
                            Text("Info").tag("Info")
                            Text("Debug").tag("Debug")
                        }
                        .pickerStyle(MenuPickerStyle())
                    }

                    HStack {
                        Text("Log to file:")
                            .frame(width: 90, alignment: .leading)
                        TextField("", text: $logFile)
                            .textFieldStyle(RoundedBorderTextFieldStyle())
                        Button("Browse...") {}
                    }
                }
                .padding(6)
            }

            HStack {
                Spacer()
                Button("Cancel") {
                    isPresented = false
                }
                Button("OK") {
                    isPresented = false
                }
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding(14)
        .frame(width: 420)
    }
}
