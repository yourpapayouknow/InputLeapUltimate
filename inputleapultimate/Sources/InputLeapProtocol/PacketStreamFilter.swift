import Foundation

public final class PacketStreamFilter {
    private var buffer = Data()

    public init() {}

    public func append(_ data: Data) {
        buffer.append(data)
    }

    public func popNextPacket() throws -> Data? {
        guard buffer.count >= 4 else {
            return nil
        }
        let b0 = UInt32(buffer[0])
        let b1 = UInt32(buffer[1])
        let b2 = UInt32(buffer[2])
        let b3 = UInt32(buffer[3])
        let length = (b0 << 24) | (b1 << 16) | (b2 << 8) | b3

        if length > ProtocolConstants.maxMessageLength {
            throw ProtocolError.invalidMessageLength(length)
        }

        let totalLength = 4 + Int(length)
        guard buffer.count >= totalLength else {
            return nil
        }

        let payload = buffer.subdata(in: 4..<totalLength)
        buffer.removeSubrange(0..<totalLength)
        return payload
    }

    public func reset() {
        buffer.removeAll()
    }
}
