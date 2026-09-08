import Foundation

public enum ProtocolError: Error, Equatable {
    case invalidMessageLength(UInt32)
    case endOfStream
    case formatMismatch
    case stringTooLong(UInt32)
    case listTooLong(UInt32)
    case unknownMessageCode(String)
}

public final class ProtocolReader {
    private let data: Data
    private var offset: Int

    public init(data: Data) {
        self.data = data
        self.offset = 0
    }

    public var bytesRemaining: Int {
        return data.count - offset
    }

    public func readUInt8() throws -> UInt8 {
        guard offset + 1 <= data.count else { throw ProtocolError.endOfStream }
        let value = data[offset]
        offset += 1
        return value
    }

    public func readUInt16() throws -> UInt16 {
        guard offset + 2 <= data.count else { throw ProtocolError.endOfStream }
        let b0 = UInt16(data[offset])
        let b1 = UInt16(data[offset + 1])
        offset += 2
        return (b0 << 8) | b1
    }

    public func readInt16() throws -> Int16 {
        return Int16(bitPattern: try readUInt16())
    }

    public func readUInt32() throws -> UInt32 {
        guard offset + 4 <= data.count else { throw ProtocolError.endOfStream }
        let b0 = UInt32(data[offset])
        let b1 = UInt32(data[offset + 1])
        let b2 = UInt32(data[offset + 2])
        let b3 = UInt32(data[offset + 3])
        offset += 4
        return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3
    }

    public func readString() throws -> String {
        let length = try readUInt32()
        guard length <= ProtocolConstants.maxStringLength else {
            throw ProtocolError.stringTooLong(length)
        }
        guard offset + Int(length) <= data.count else { throw ProtocolError.endOfStream }
        let subData = data.subdata(in: offset..<offset + Int(length))
        offset += Int(length)
        guard let str = String(data: subData, encoding: .utf8) else {
            throw ProtocolError.formatMismatch
        }
        return str
    }

    // 读取带调用方限定长度的数据。
    public func readData(maxLength: UInt32 = ProtocolConstants.maxListLength) throws -> Data {
        let length = try readUInt32()
        guard length <= maxLength else {
            throw ProtocolError.listTooLong(length)
        }
        guard offset + Int(length) <= data.count else { throw ProtocolError.endOfStream }
        let subData = data.subdata(in: offset..<offset + Int(length))
        offset += Int(length)
        return subData
    }

    public func readRawBytes(count: Int) throws -> Data {
        guard offset + count <= data.count else { throw ProtocolError.endOfStream }
        let subData = data.subdata(in: offset..<offset + count)
        offset += count
        return subData
    }
}

public final class ProtocolWriter {
    public private(set) var data: Data

    public init() {
        self.data = Data()
    }

    public func writeUInt8(_ value: UInt8) {
        data.append(value)
    }

    public func writeUInt16(_ value: UInt16) {
        data.append(UInt8((value >> 8) & 0xFF))
        data.append(UInt8(value & 0xFF))
    }

    public func writeInt16(_ value: Int16) {
        writeUInt16(UInt16(bitPattern: value))
    }

    public func writeUInt32(_ value: UInt32) {
        data.append(UInt8((value >> 24) & 0xFF))
        data.append(UInt8((value >> 16) & 0xFF))
        data.append(UInt8((value >> 8) & 0xFF))
        data.append(UInt8(value & 0xFF))
    }

    public func writeString(_ value: String) {
        let utf8 = Data(value.utf8)
        writeUInt32(UInt32(utf8.count))
        data.append(utf8)
    }

    public func writeData(_ value: Data) {
        writeUInt32(UInt32(value.count))
        data.append(value)
    }

    public func writeRawBytes(_ bytes: Data) {
        data.append(bytes)
    }

    public func framePayload() -> Data {
        var framed = Data()
        let len = UInt32(data.count)
        framed.append(UInt8((len >> 24) & 0xFF))
        framed.append(UInt8((len >> 16) & 0xFF))
        framed.append(UInt8((len >> 8) & 0xFF))
        framed.append(UInt8(len & 0xFF))
        framed.append(data)
        return framed
    }
}
