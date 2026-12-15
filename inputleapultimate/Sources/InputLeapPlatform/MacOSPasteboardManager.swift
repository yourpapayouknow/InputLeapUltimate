import Foundation
import AppKit

public struct MacOSPasteboardSnapshot: Equatable, Sendable {
    public let text: String?
    public let fileURLs: [URL]
    public let image: MacOSPasteboardImage?
}

public enum MacOSPasteboardImage: Equatable, Sendable {
    case bitmap(Data)
    case png(Data)
}

public final class MacOSPasteboardManager {
    private static let bitmapType = NSPasteboard.PasteboardType("com.microsoft.bmp")

    private let pasteboard: NSPasteboard
    private var lastChangeCount: Int

    public init(pasteboard: NSPasteboard = .general) {
        self.pasteboard = pasteboard
        self.lastChangeCount = pasteboard.changeCount
    }

    /// 读取一致性保护：外部写入期间若 changeCount 变化，强制下一轮重读，避免只播报部分条目。
    public func forceRefresh() {
        lastChangeCount = -1
    }

    public func currentChangeCount() -> Int {
        pasteboard.changeCount
    }

    public func itemCount() -> Int {
        pasteboard.pasteboardItems?.count ?? 0
    }

    public func hasChanged() -> Bool {
        let current = pasteboard.changeCount
        if current != lastChangeCount {
            lastChangeCount = current
            return true
        }
        return false
    }

    // 读取剪贴板快照：文件优先，只有没有文件 URL 时才取图像。
    public func readSnapshot() -> MacOSPasteboardSnapshot {
        let objects = pasteboard.readObjects(
            forClasses: [NSURL.self],
            options: [.urlReadingFileURLsOnly: true]
        ) as? [NSURL]
        let fileURLs = objects?.map { $0 as URL } ?? []
        let image = fileURLs.isEmpty ? readImage() : nil
        return MacOSPasteboardSnapshot(
            text: pasteboard.string(forType: .string),
            fileURLs: fileURLs,
            image: image
        )
    }

    public func setText(_ text: String) {
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
        lastChangeCount = pasteboard.changeCount
    }

    @discardableResult
    public func setImage(_ image: MacOSPasteboardImage) -> Bool {
        pasteboard.clearContents()
        let succeeded: Bool
        switch image {
        case .bitmap(let data):
            succeeded = Self.bmp(fromDIB: data).map {
                pasteboard.setData($0, forType: Self.bitmapType)
            } ?? false
        case .png(let data):
            succeeded = pasteboard.setData(data, forType: .png)
        }
        lastChangeCount = pasteboard.changeCount
        return succeeded
    }

    @discardableResult
    public func setFileURLs(_ urls: [URL]) -> Bool {
        guard !urls.isEmpty else { return false }
        pasteboard.clearContents()
        let succeeded = pasteboard.writeObjects(urls.map { $0 as NSURL })
        lastChangeCount = pasteboard.changeCount
        return succeeded
    }

    private func readImage() -> MacOSPasteboardImage? {
        if let data = pasteboard.data(forType: .png) {
            return .png(data)
        }
        if let data = pasteboard.data(forType: Self.bitmapType),
           let dib = Self.dib(fromBMP: data) {
            return .bitmap(dib)
        }
        guard let tiff = pasteboard.data(forType: .tiff),
              let representation = NSBitmapImageRep(data: tiff),
              let png = representation.representation(using: .png, properties: [:]) else {
            return nil
        }
        return .png(png)
    }

    private static func bmp(fromDIB data: Data) -> Data? {
        guard data.count >= 40 else { return nil }
        let offset: UInt32 = 54
        let size = UInt32(clamping: data.count + 14)
        var header: [UInt8] = [66, 77]
        header += littleEndianBytes(size)
        header += [0, 0, 0, 0]
        header += littleEndianBytes(offset)
        return Data(header) + data
    }

    private static func dib(fromBMP data: Data) -> Data? {
        guard data.count > 54, data[0] == 66, data[1] == 77 else { return nil }
        let offset = Int(
            UInt32(data[10])
                | UInt32(data[11]) << 8
                | UInt32(data[12]) << 16
                | UInt32(data[13]) << 24
        )
        guard offset >= 54, offset <= data.count else { return nil }
        if offset == 54 { return Data(data.dropFirst(14)) }
        return Data(data[14..<54]) + Data(data[offset...])
    }

    private static func littleEndianBytes(_ value: UInt32) -> [UInt8] {
        [
            UInt8(truncatingIfNeeded: value),
            UInt8(truncatingIfNeeded: value >> 8),
            UInt8(truncatingIfNeeded: value >> 16),
            UInt8(truncatingIfNeeded: value >> 24),
        ]
    }

}
