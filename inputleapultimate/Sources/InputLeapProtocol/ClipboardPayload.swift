import Foundation

public enum ClipboardImage: Equatable, Sendable {
    case bitmap(Data)
    case png(Data)
}

public struct ClipboardSnapshot: Equatable, Sendable {
    public let text: String?
    public let fileOffer: FileClipboardOffer?
    public let image: ClipboardImage?

    public init(text: String? = nil, fileOffer: FileClipboardOffer? = nil) {
        self.text = text
        self.fileOffer = fileOffer
        self.image = nil
    }

    public init(
        image: ClipboardImage,
        text: String? = nil,
        fileOffer: FileClipboardOffer? = nil
    ) {
        self.text = text
        self.fileOffer = fileOffer
        self.image = image
    }
}

public enum ClipboardPayload {
    public static let textFormat: UInt32 = 0
    public static let bitmapFormat: UInt32 = 2
    public static let pngFormat: UInt32 = 3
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
        if let image = snapshot.image {
            switch image {
            case .bitmap(let data):
                formats.append((bitmapFormat, data))
            case .png(let data):
                formats.append((pngFormat, data))
            }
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
            var image: ClipboardImage?
            for _ in 0..<count {
                let format = try reader.readUInt32()
                let data = try reader.readData(maxLength: ProtocolConstants.maxMessageLength)
                switch format {
                case textFormat:
                    text = text ?? String(data: data, encoding: .utf8)
                case legacyNativeTextFormat where allowLegacyNativeFormat:
                    text = text ?? String(data: data, encoding: .utf8)
                case bitmapFormat:
                    image = image ?? .bitmap(data)
                case pngFormat:
                    image = image ?? .png(data)
                case fileOfferFormat:
                    if let message = try? FileClipboardMessage.decode(data),
                       case .offer(let offer) = message {
                        fileOffer = offer
                    }
                default:
                    continue
                }
            }
            if let image {
                return ClipboardSnapshot(image: image, text: text, fileOffer: fileOffer)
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
