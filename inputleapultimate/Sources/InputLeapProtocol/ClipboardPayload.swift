import Foundation

public enum ClipboardPayload {
    public static let textFormat: UInt32 = 0
    public static let legacyNativeTextFormat: UInt32 = 3

    public static func encodeText(
        _ text: String,
        useLegacyNativeFormat: Bool = false
    ) -> Data {
        let writer = ProtocolWriter()
        writer.writeUInt32(1)
        writer.writeUInt32(useLegacyNativeFormat ? legacyNativeTextFormat : textFormat)
        writer.writeData(Data(text.utf8))
        return writer.data
    }

    public static func decodeText(
        _ payload: Data,
        allowLegacyNativeFormat: Bool = false
    ) -> String? {
        do {
            let reader = ProtocolReader(data: payload)
            let count = try reader.readUInt32()
            for _ in 0..<count {
                let format = try reader.readUInt32()
                let data = try reader.readData()
                guard format == textFormat
                    || (allowLegacyNativeFormat && format == legacyNativeTextFormat)
                else {
                    continue
                }
                return String(data: data, encoding: .utf8)
            }
        } catch {
            return nil
        }
        return nil
    }
}
