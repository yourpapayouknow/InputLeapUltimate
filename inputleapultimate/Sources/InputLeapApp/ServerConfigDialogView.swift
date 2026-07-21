import SwiftUI

struct ServerConfigDialogView: View {
    @Binding var isPresented: Bool
    @State private var selectedTab: Int = 0

    // Grid State: 5 columns x 3 rows (5x3 grid)
    @State private var gridScreens: [[String?]] = [
        [nil, nil, nil, nil, nil],
        [nil, nil, "bogon", nil, nil], // Center screen is server by default
        [nil, nil, nil, nil, nil]
    ]

    var body: some View {
        VStack(spacing: 12) {
            Picker("", selection: $selectedTab) {
                Text("Screens and links").tag(0)
                Text("Hotkeys").tag(1)
            }
            .pickerStyle(SegmentedPickerStyle())
            .padding(.horizontal)

            if selectedTab == 0 {
                // Tab 1: Screens and links
                VStack(spacing: 12) {
                    HStack {
                        // Trashcan Widget
                        VStack {
                            Image(systemName: "trash")
                                .font(.title)
                                .foregroundColor(.red)
                            Text("Trash")
                                .font(.caption2)
                        }
                        .frame(width: 60, height: 60)
                        .background(Color.gray.opacity(0.1))
                        .cornerRadius(6)

                        Spacer()

                        Text("Configure the layout of your InputLeap server configuration.\nDrag new screens onto the grid or double-click to edit.")
                            .font(.caption)
                            .multilineTextAlignment(.center)
                            .foregroundColor(.secondary)

                        Spacer()

                        // New Screen Drag Source Widget
                        VStack {
                            Image(systemName: "display")
                                .font(.title)
                                .foregroundColor(.accentColor)
                            Text("New Screen")
                                .font(.caption2)
                        }
                        .frame(width: 60, height: 60)
                        .background(Color.accentColor.opacity(0.1))
                        .cornerRadius(6)
                    }
                    .padding(.horizontal)

                    // 5x3 Grid View
                    VStack(spacing: 6) {
                        ForEach(0..<3, id: \.self) { row in
                            HStack(spacing: 6) {
                                ForEach(0..<5, id: \.self) { col in
                                    GridCellView(screenName: gridScreens[row][col], isCenter: row == 1 && col == 2)
                                }
                            }
                        }
                    }
                    .padding(8)
                    .background(Color(NSColor.controlBackgroundColor))
                    .cornerRadius(6)
                    .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.gray.opacity(0.3)))
                }
            } else {
                // Tab 2: Hotkeys
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        VStack(alignment: .leading) {
                            Text("Hotkeys:")
                                .font(.caption)
                                .bold()
                            List {
                                Text("Ctrl+Alt+S -> Switch to Server")
                            }
                        }

                        VStack(alignment: .leading) {
                            Text("Actions:")
                                .font(.caption)
                                .bold()
                            List {
                                Text("switchToScreen(bogon)")
                            }
                        }
                    }

                    HStack {
                        Button("New") {}
                        Button("Edit") {}
                        Button("Remove") {}
                        Spacer()
                    }
                }
                .padding(.horizontal)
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
            .padding(.horizontal)
        }
        .padding(.vertical, 12)
        .frame(width: 620, height: 440)
    }
}

struct GridCellView: View {
    let screenName: String?
    let isCenter: Bool

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 4)
                .fill(screenName != nil ? (isCenter ? Color.accentColor.opacity(0.2) : Color.blue.opacity(0.1)) : Color(NSColor.windowBackgroundColor))
                .overlay(RoundedRectangle(cornerRadius: 4).stroke(screenName != nil ? Color.accentColor : Color.gray.opacity(0.3), lineWidth: screenName != nil ? 1.5 : 1))

            if let name = screenName {
                VStack(spacing: 2) {
                    Image(systemName: isCenter ? "desktopcomputer" : "laptopcomputer")
                        .font(.title3)
                        .foregroundColor(isCenter ? .accentColor : .primary)
                    Text(name)
                        .font(.caption2)
                        .bold()
                }
            }
        }
        .frame(height: 70)
    }
}
