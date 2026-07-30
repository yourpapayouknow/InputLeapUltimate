import Foundation

public struct ClipboardSnapshot: Equatable, Sendable {
    public let text: String?
    public let fileOffer: FileClipboardOffer?

    public init(text: String? = nil, fileOffer: FileClipboardOffer? = nil) {
        self.text = text
        self.fileOffer = fileOffer
    }
}

public enum ClipboardPayload {
    public static let textFormat: UInt32 = 0
    public static let legacyNativeTextFormat: UInt32 = 3
    public static let fileOfferFormat: UInt32 = 0x494C_4643 // ILFC

    public static func encodeText(
        _ text: String,
        useLegacyNativeFormat: Bool = false
    ) -> Data {
        encode([
            (
                useLegacyNativeFormat ? legacyNativeTextFormat : textFormat,
                Data(text.utf8)
            ),
        ])
    }

    public static func encode(_ snapshot: ClipboardSnapshot) throws -> Data {
        var formats: [(UInt32, Data)] = []
        if let text = snapshot.text {
            formats.append((textFormat, Data(text.utf8)))
        }
        if let offer = snapshot.fileOffer {
            formats.append((
                fileOfferFormat,
                try FileClipboardMessage.offer(offer).encode()
            ))
        }
        return encode(formats)
    }

    private static func encode(_ formats: [(UInt32, Data)]) -> Data {
        let writer = ProtocolWriter()
        writer.writeUInt32(UInt32(formats.count))
        for (format, data) in formats {
            writer.writeUInt32(format)
            writer.writeData(data)
        }
        return writer.data
    }

    public static func decode(
        _ payload: Data,
        allowLegacyNativeFormat: Bool = false
    ) -> ClipboardSnapshot? {
        do {
            let reader = ProtocolReader(data: payload)
            let count = try reader.readUInt32()
            var text: String?
            var fileOffer: FileClipboardOffer?
            for _ in 0..<count {
                let format = try reader.readUInt32()
                let data = try reader.readData()
                switch format {
                case textFormat:
                    text = text ?? String(data: data, encoding: .utf8)
                case legacyNativeTextFormat where allowLegacyNativeFormat:
                    text = text ?? String(data: data, encoding: .utf8)
                case fileOfferFormat:
                    if let message = try? FileClipboardMessage.decode(data),
                       case .offer(let offer) = message {
                        fileOffer = offer
                    }
                default:
                    continue
                }
            }
            return ClipboardSnapshot(text: text, fileOffer: fileOffer)
        } catch {
            return nil
        }
    }

    public static func decodeText(
        _ payload: Data,
        allowLegacyNativeFormat: Bool = false
    ) -> String? {
        decode(
            payload,
            allowLegacyNativeFormat: allowLegacyNativeFormat
        )?.text
    }
}
