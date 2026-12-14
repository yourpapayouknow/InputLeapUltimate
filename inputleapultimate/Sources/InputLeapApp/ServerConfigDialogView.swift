import SwiftUI

private enum ServerConfigEditor {
    case newScreen(row: Int, column: Int)
    case renameScreen(row: Int, column: Int)
    case newHotkey
    case editHotkey(UUID)
    case newAction(UUID)
    case editAction(hotkey: UUID, index: Int)
}

struct ServerConfigDialogView: View {
    @ObservedObject var model: AppModel
    @Binding var isPresented: Bool
    @State private var draft: ServerConfiguration
    @State private var selectedHotkey: UUID?
    @State private var selectedAction: Int?
    @State private var editor: ServerConfigEditor?
    @State private var editorText = ""

    init(model: AppModel, isPresented: Binding<Bool>) {
        self.model = model
        _isPresented = isPresented
        _draft = State(initialValue: model.serverConfiguration)
    }

    var body: some View {
        VStack(spacing: 6) {
            TabView {
                screensTab
                    .tabItem { Text("Screens and links") }
                hotkeysTab
                    .tabItem { Text("Hotkeys") }
                advancedTab
                    .tabItem { Text("Advanced server settings") }
            }

            HStack(spacing: 6) {
                Spacer()
                Button("Cancel") { isPresented = false }
                    .glassButtonStyle()
                Button("OK") {
                    model.applyServerConfiguration(draft)
                    isPresented = false
                }
                .keyboardShortcut(.defaultAction)
                .glassButtonStyle(prominent: true)
            }
        }
        .padding(8)
        .frame(width: 816, height: 545)
        .groupBoxStyle(GlassGroupBoxStyle())
        .alert(AppLocalization.text(editorTitle, language: model.settings.language), isPresented: editorPresented) {
            TextField("", text: $editorText)
            Button("Cancel", role: .cancel) { editor = nil }
            Button("OK") { commitEditor() }
                .disabled(editorText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
        }
    }

    private var screensTab: some View {
        VStack(spacing: 6) {
            HStack {
                GlassCard(cornerRadius: 10) {
                    VStack(spacing: 2) {
                        Image(systemName: "trash")
                            .font(.system(size: 36))
                        Text("Trash").font(.caption)
                    }
                    .frame(width: 76, height: 64)
                }
                .help("Drag a screen from the grid to the trashcan to remove it.")
                .dropDestination(for: String.self) { items, _ in
                    guard let token = items.first, token.hasPrefix("screen:") else { return false }
                    removeScreen(named: String(token.dropFirst("screen:".count)))
                    return true
                }

                Spacer()
                Text("Configure the layout of your InputLeap server configuration.")
                    .multilineTextAlignment(.center)
                Spacer()

                GlassCard(cornerRadius: 10) {
                    VStack(spacing: 2) {
                        Image(systemName: "display")
                            .font(.system(size: 36))
                        Text("New Screen").font(.caption)
                    }
                    .frame(width: 76, height: 64)
                }
                .help("Drag this button to the grid to add a new screen.")
                .draggable("new-screen")
            }

            GlassCard(cornerRadius: 12) {
                Grid(horizontalSpacing: 4, verticalSpacing: 4) {
                    ForEach(0..<3, id: \.self) { row in
                        GridRow {
                            ForEach(0..<5, id: \.self) { column in
                                screenCell(row: row, column: column)
                            }
                        }
                    }
                }
                .padding(6)
                .frame(maxWidth: .infinity, minHeight: 273, maxHeight: 273)
            }

            Text("Drag new screens to the grid or move existing ones around.\nDrag a screen to the trashcan to delete it.\nDouble click on a screen to edit its settings.")
                .multilineTextAlignment(.center)
            Spacer(minLength: 0)
        }
        .padding(6)
    }

    private var hotkeysTab: some View {
        HStack(spacing: 6) {
            GroupBox("Hotkeys") {
                HStack(alignment: .top, spacing: 6) {
                    List(selection: $selectedHotkey) {
                        ForEach(draft.hotkeys) { hotkey in
                            Text(hotkey.key).tag(hotkey.id)
                        }
                    }
                    VStack(alignment: .leading, spacing: 4) {
                        Button("New") { begin(.newHotkey, text: "") }
                            .glassButtonStyle()
                        Button("Edit") {
                            guard let id = selectedHotkey, let hotkey = draft.hotkeys.first(where: { $0.id == id }) else { return }
                            begin(.editHotkey(id), text: hotkey.key)
                        }
                        .disabled(selectedHotkey == nil)
                        .glassButtonStyle()
                        Button("Remove") { removeSelectedHotkey() }
                            .disabled(selectedHotkey == nil)
                            .glassButtonStyle()
                        Spacer()
                    }
                    .frame(width: 76)
                }
                .padding(4)
            }

            GroupBox("Actions") {
                HStack(alignment: .top, spacing: 6) {
                    List(selection: $selectedAction) {
                        if let hotkey = selectedHotkeyValue {
                            ForEach(hotkey.actions.indices, id: \.self) { index in
                                Text(hotkey.actions[index]).tag(index)
                            }
                        }
                    }
                    VStack(alignment: .leading, spacing: 4) {
                        Button("New") {
                            guard let id = selectedHotkey else { return }
                            begin(.newAction(id), text: "")
                        }
                        .disabled(selectedHotkey == nil)
                        .glassButtonStyle()
                        Button("Edit") {
                            guard let id = selectedHotkey, let index = selectedAction,
                                  let hotkey = selectedHotkeyValue, hotkey.actions.indices.contains(index) else { return }
                            begin(.editAction(hotkey: id, index: index), text: hotkey.actions[index])
                        }
                        .disabled(selectedAction == nil)
                        .glassButtonStyle()
                        Button("Remove") { removeSelectedAction() }
                            .disabled(selectedAction == nil)
                            .glassButtonStyle()
                        Spacer()
                    }
                    .frame(width: 76)
                }
                .padding(4)
            }
        }
        .padding(6)
        .onChange(of: selectedHotkey) { _ in selectedAction = nil }
    }

    private var advancedTab: some View {
        VStack(spacing: 6) {
            HStack(alignment: .top, spacing: 6) {
                GroupBox("Switch") {
                    VStack(alignment: .leading, spacing: 4) {
                        timedOption("Switch after waiting", enabled: $draft.switchAfterWaiting, value: $draft.switchDelay)
                        timedOption("Switch on double tap within", enabled: $draft.switchOnDoubleTap, value: $draft.doubleTapDelay)
                        Text("Bump against the screen edge with the mouse pointer twice in quick succession.")
                            .fixedSize(horizontal: false, vertical: true)
                        Spacer()
                    }
                    .padding(4)
                }

                GroupBox("Options") {
                    VStack(alignment: .leading, spacing: 4) {
                        timedOption("Check clients every", enabled: $draft.checkClients, value: $draft.heartbeat)
                        Toggle("Use relative mouse moves", isOn: $draft.relativeMouseMoves).toggleStyle(.checkbox)
                        Toggle("Synchronize screen savers", isOn: $draft.synchronizeScreenSavers).toggleStyle(.checkbox)
                        Toggle("Don't take foreground window on Windows servers", isOn: $draft.keepForegroundOnWindows).toggleStyle(.checkbox)
                        Toggle("Ignore auto config clients", isOn: $draft.ignoreAutoConfigClients).toggleStyle(.checkbox)
                        Toggle("Enable drag and drop file transfers", isOn: $draft.enableDragAndDrop).toggleStyle(.checkbox)
                        Toggle("Enable clipboard sharing", isOn: $draft.enableClipboard).toggleStyle(.checkbox)
                        HStack(spacing: 6) {
                            Text("Max Clipboard sharing size")
                            TextField("", value: $draft.clipboardSize, format: .number)
                                .frame(width: 110)
                                .disabled(!draft.enableClipboard)
                        }
                    }
                    .padding(4)
                }
            }

            GroupBox("Dead corners") {
                VStack(alignment: .leading, spacing: 4) {
                    HStack(spacing: 6) {
                        Toggle("Top-left", isOn: $draft.deadCornerTopLeft).toggleStyle(.checkbox)
                        Spacer()
                        Toggle("Top-right", isOn: $draft.deadCornerTopRight).toggleStyle(.checkbox)
                    }
                    HStack(spacing: 6) {
                        Toggle("Bottom-left", isOn: $draft.deadCornerBottomLeft).toggleStyle(.checkbox)
                        Spacer()
                        Toggle("Bottom-right", isOn: $draft.deadCornerBottomRight).toggleStyle(.checkbox)
                    }
                    HStack(spacing: 6) {
                        Spacer()
                        Text("Corner Size:")
                        TextField("", value: $draft.deadCornerSize, format: .number)
                            .frame(width: 80)
                        Spacer()
                    }
                }
                .padding(4)
            }
            Spacer(minLength: 0)
        }
        .padding(6)
    }

    @ViewBuilder
    private func screenCell(row: Int, column: Int) -> some View {
        let name = draft.gridScreens[row][column]
        Group {
            if let name {
                cellContents(name)
                    .draggable("screen:\(name)")
            } else {
                cellContents(nil)
            }
        }
        .contentShape(Rectangle())
        .onTapGesture(count: 2) {
            guard let name else { return }
            begin(.renameScreen(row: row, column: column), text: name)
        }
        .dropDestination(for: String.self) { items, _ in
            guard let token = items.first else { return false }
            if token == "new-screen" {
                begin(.newScreen(row: row, column: column), text: "")
                return true
            }
            guard token.hasPrefix("screen:") else { return false }
            let name = String(token.dropFirst("screen:".count))
            moveScreen(named: name, toRow: row, column: column)
            return true
        }
    }

    private func cellContents(_ name: String?) -> some View {
        ZStack {
            Rectangle()
                .fill(name == nil ? Color.primary.opacity(0.04) : Color.accentColor.opacity(0.16))
            Rectangle()
                .stroke(name == nil ? Color(nsColor: .separatorColor) : Color.accentColor)
            if let name {
                VStack(spacing: 2) {
                    Image(systemName: "display")
                    Text(name).lineLimit(1)
                }
            }
        }
        .frame(maxWidth: .infinity, minHeight: 78)
    }

    private func timedOption(_ title: String, enabled: Binding<Bool>, value: Binding<Int>) -> some View {
        HStack(spacing: 6) {
            Toggle(AppLocalization.text(title, language: model.settings.language), isOn: enabled).toggleStyle(.checkbox)
            Spacer()
            TextField("", value: value, format: .number)
                .frame(width: 72)
                .disabled(!enabled.wrappedValue)
            Text("ms")
        }
    }

    private var selectedHotkeyValue: HotkeyConfiguration? {
        guard let selectedHotkey else { return nil }
        return draft.hotkeys.first { $0.id == selectedHotkey }
    }

    private var editorTitle: String {
        switch editor {
        case .newScreen: return "New Screen"
        case .renameScreen: return "Edit Screen"
        case .newHotkey: return "New Hotkey"
        case .editHotkey: return "Edit Hotkey"
        case .newAction: return "New Action"
        case .editAction: return "Edit Action"
        case nil: return ""
        }
    }

    private var editorPresented: Binding<Bool> {
        Binding(
            get: { editor != nil },
            set: { if !$0 { editor = nil } }
        )
    }

    private func begin(_ editor: ServerConfigEditor, text: String) {
        editorText = text
        self.editor = editor
    }

    private func commitEditor() {
        let text = editorText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty, let editor else { return }

        switch editor {
        case .newScreen(let row, let column), .renameScreen(let row, let column):
            draft.gridScreens[row][column] = text
        case .newHotkey:
            let hotkey = HotkeyConfiguration(key: text)
            draft.hotkeys.append(hotkey)
            selectedHotkey = hotkey.id
        case .editHotkey(let id):
            guard let index = draft.hotkeys.firstIndex(where: { $0.id == id }) else { break }
            draft.hotkeys[index].key = text
        case .newAction(let id):
            guard let index = draft.hotkeys.firstIndex(where: { $0.id == id }) else { break }
            draft.hotkeys[index].actions.append(text)
            selectedAction = draft.hotkeys[index].actions.indices.last
        case .editAction(let id, let actionIndex):
            guard let index = draft.hotkeys.firstIndex(where: { $0.id == id }),
                  draft.hotkeys[index].actions.indices.contains(actionIndex) else { break }
            draft.hotkeys[index].actions[actionIndex] = text
        }
        self.editor = nil
    }

    private func moveScreen(named name: String, toRow row: Int, column: Int) {
        draft.moveScreen(named: name, toRow: row, column: column)
    }

    private func removeScreen(named name: String) {
        draft.removeScreen(named: name)
    }

    private func removeSelectedHotkey() {
        guard let selectedHotkey else { return }
        draft.hotkeys.removeAll { $0.id == selectedHotkey }
        self.selectedHotkey = nil
        selectedAction = nil
    }

    private func removeSelectedAction() {
        guard let selectedHotkey,
              let hotkeyIndex = draft.hotkeys.firstIndex(where: { $0.id == selectedHotkey }),
              let selectedAction,
              draft.hotkeys[hotkeyIndex].actions.indices.contains(selectedAction) else { return }
        draft.hotkeys[hotkeyIndex].actions.remove(at: selectedAction)
        self.selectedAction = nil
    }
}
