import Foundation
import AppKit

public final class MacOSPasteboardManager {
    private let pasteboard: NSPasteboard
    private var lastChangeCount: Int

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

    public func setText(_ text: String) {
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
        lastChangeCount = pasteboard.changeCount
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

            if fmt == 2 && !subData.count.isMultiple(of: 2) {
                return nil
            }
            if fmt == 3 || fmt == 2 {
                if let str = String(data: subData, encoding: fmt == 3 ? .utf8 : .utf16BigEndian) {
                    return str
                }
            }
        }
        return nil
    }
}
