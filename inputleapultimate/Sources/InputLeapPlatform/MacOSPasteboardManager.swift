import Foundation
import AppKit

public final class MacOSPasteboardManager {
    private static let lazyFileMarker = NSPasteboard.PasteboardType("org.inputleap.lazy-file")

    private let pasteboard: NSPasteboard
    private var lastChangeCount: Int
    private var lazyFileProviders: [LazyFileURLProvider] = []

    public init(pasteboard: NSPasteboard = .general) {
        self.pasteboard = pasteboard
        self.lastChangeCount = pasteboard.changeCount
    }

    public func hasChanged() -> Bool {
        let current = pasteboard.changeCount
        if current != lastChangeCount {
            lastChangeCount = current
            return true
        }
        return false
    }

    public func getCurrentText() -> String? {
        return pasteboard.string(forType: .string)
    }

    public func getCurrentFileURLs() -> [URL] {
        guard pasteboard.availableType(from: [Self.lazyFileMarker]) == nil else {
            return []
        }
        let objects = pasteboard.readObjects(
            forClasses: [NSURL.self],
            options: [.urlReadingFileURLsOnly: true]
        ) as? [NSURL]
        return objects?.map { $0 as URL } ?? []
    }

    public func setText(_ text: String) {
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
        lazyFileProviders.removeAll()
        lastChangeCount = pasteboard.changeCount
    }

    @discardableResult
    public func setLazyFileURLs(_ resolvers: [() -> URL?]) -> Bool {
        guard !resolvers.isEmpty else { return false }

        let providers = resolvers.map(LazyFileURLProvider.init)
        let items = providers.map { provider in
            let item = NSPasteboardItem()
            item.setString("1", forType: Self.lazyFileMarker)
            item.setDataProvider(provider, forTypes: [.fileURL])
            return item
        }

        pasteboard.clearContents()
        guard pasteboard.writeObjects(items) else { return false }
        lazyFileProviders = providers
        lastChangeCount = pasteboard.changeCount
        return true
    }

    public func marshallTextPayload(_ text: String) -> Data {
        let utf8Bytes = Data(text.utf8)
        var data = Data()

        // Write formatCount = 1
        var count: UInt32 = UInt32(1).bigEndian
        withUnsafeBytes(of: &count) { data.append(contentsOf: $0) }

        // Format 3 = Plain UTF-8 Text
        var format: UInt32 = UInt32(3).bigEndian
        withUnsafeBytes(of: &format) { data.append(contentsOf: $0) }

        // Byte count
        var len = UInt32(utf8Bytes.count).bigEndian
        withUnsafeBytes(of: &len) { data.append(contentsOf: $0) }

        data.append(utf8Bytes)
        return data
    }

    public func unmarshallTextPayload(_ payload: Data) -> String? {
        guard payload.count >= 12 else { return nil }

        let formatCount = payload.withUnsafeBytes { ptr -> UInt32 in
            let b0 = UInt32(ptr[0])
            let b1 = UInt32(ptr[1])
            let b2 = UInt32(ptr[2])
            let b3 = UInt32(ptr[3])
            return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3
        }

        var offset = 4
        for _ in 0..<formatCount {
            guard offset + 8 <= payload.count else { return nil }
            let fmt = payload.withUnsafeBytes { ptr -> UInt32 in
                let b0 = UInt32(ptr[offset])
                let b1 = UInt32(ptr[offset + 1])
                let b2 = UInt32(ptr[offset + 2])
                let b3 = UInt32(ptr[offset + 3])
                return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3
            }
            offset += 4

            let byteCount = payload.withUnsafeBytes { ptr -> UInt32 in
                let b0 = UInt32(ptr[offset])
                let b1 = UInt32(ptr[offset + 1])
                let b2 = UInt32(ptr[offset + 2])
                let b3 = UInt32(ptr[offset + 3])
                return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3
            }
            offset += 4

            guard offset + Int(byteCount) <= payload.count else { return nil }
            let subData = payload.subdata(in: offset..<offset + Int(byteCount))
            offset += Int(byteCount)

            let encoding: String.Encoding?
            switch fmt {
            case 1:
                encoding = .ascii
            case 2:
                guard subData.count.isMultiple(of: 2) else { return nil }
                encoding = .utf16BigEndian
            case 3:
                encoding = .utf8
            default:
                encoding = nil
            }
            if let encoding, let string = String(data: subData, encoding: encoding) {
                return string
            }
        }
        return nil
    }
}

private final class LazyFileURLProvider: NSObject, NSPasteboardItemDataProvider {
    private let resolve: () -> URL?

    init(resolve: @escaping () -> URL?) {
        self.resolve = resolve
    }

    func pasteboard(
        _ pasteboard: NSPasteboard?,
        item: NSPasteboardItem,
        provideDataForType type: NSPasteboard.PasteboardType
    ) {
        guard type == .fileURL, let url = resolve() else { return }
        item.setString(url.absoluteString, forType: .fileURL)
    }
}
