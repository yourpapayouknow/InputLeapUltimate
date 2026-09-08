import Foundation

public enum Message: Equatable, Sendable {
    case hello(major: UInt16, minor: UInt16)
    case helloBack(major: UInt16, minor: UInt16, clientName: String)
    case noOp
    case close
    case enter(x: UInt16, y: UInt16, seqNum: UInt32, mask: UInt16)
    case leave
    case clipboardGrabbed(id: UInt8, seqNum: UInt32)
    case screensaver(on: UInt8)
    case resetOptions
    case infoAck
    case queryInfo
    case keyDown(key: UInt16, mask: UInt16, button: UInt16)
    case keyRepeat(key: UInt16, mask: UInt16, count: UInt16, button: UInt16)
    case keyUp(key: UInt16, mask: UInt16, button: UInt16)
    case mouseDown(button: UInt8)
    case mouseUp(button: UInt8)
    case mouseMove(x: UInt16, y: UInt16)
    case mouseRelative(dx: Int16, dy: Int16)
    case mouseWheel(xDelta: Int16, yDelta: Int16)
    case clipboard(id: UInt8, seqNum: UInt32, mark: UInt8, data: Data)
    case info(x: UInt16, y: UInt16, w: UInt16, h: UInt16, warp: UInt16, mx: UInt16, my: UInt16)
    case setOptions(options: [UInt32])
    case fileTransfer(mark: UInt8, data: Data)
    case dragInfo(fileCount: UInt16, data: Data)
    case fileClipboard(data: Data)
    case incompatible(major: UInt16, minor: UInt16)
    case busy
    case unknown
    case bad
    case keepAlive

    public static func decode(payload: Data) throws -> Message {
        let reader = ProtocolReader(data: payload)

        if payload.count >= 7 {
            let barrierData = try reader.readRawBytes(count: 7)
            if String(data: barrierData, encoding: .ascii) == "Barrier" {
                let major = try reader.readUInt16()
                let minor = try reader.readUInt16()
                if reader.bytesRemaining > 0 {
                    let name = try reader.readString()
                    return .helloBack(major: major, minor: minor, clientName: name)
                } else {
                    return .hello(major: major, minor: minor)
                }
            }
        }

        let payloadReader = ProtocolReader(data: payload)
        let codeData = try payloadReader.readRawBytes(count: 4)
        guard let code = String(data: codeData, encoding: .ascii) else {
            throw ProtocolError.formatMismatch
        }

        switch code {
        case "CNOP":
            return .noOp
        case "CBYE":
            return .close
        case "CINN":
            let x = try payloadReader.readUInt16()
            let y = try payloadReader.readUInt16()
            let seq = try payloadReader.readUInt32()
            let mask = try payloadReader.readUInt16()
            return .enter(x: x, y: y, seqNum: seq, mask: mask)
        case "COUT":
            return .leave
        case "CCLP":
            let id = try payloadReader.readUInt8()
            let seq = try payloadReader.readUInt32()
            return .clipboardGrabbed(id: id, seqNum: seq)
        case "CSEC":
            let on = try payloadReader.readUInt8()
            return .screensaver(on: on)
        case "CROP":
            return .resetOptions
        case "CIAK":
            return .infoAck
        case "QINF":
            return .queryInfo
        case "DKDN":
            let key = try payloadReader.readUInt16()
            let mask = try payloadReader.readUInt16()
            let button = try payloadReader.readUInt16()
            return .keyDown(key: key, mask: mask, button: button)
        case "DKRP":
            let key = try payloadReader.readUInt16()
            let mask = try payloadReader.readUInt16()
            let count = try payloadReader.readUInt16()
            let button = try payloadReader.readUInt16()
            return .keyRepeat(key: key, mask: mask, count: count, button: button)
        case "DKUP":
            let key = try payloadReader.readUInt16()
            let mask = try payloadReader.readUInt16()
            let button = try payloadReader.readUInt16()
            return .keyUp(key: key, mask: mask, button: button)
        case "DMDN":
            let button = try payloadReader.readUInt8()
            return .mouseDown(button: button)
        case "DMUP":
            let button = try payloadReader.readUInt8()
            return .mouseUp(button: button)
        case "DMMV":
            let x = try payloadReader.readUInt16()
            let y = try payloadReader.readUInt16()
            return .mouseMove(x: x, y: y)
        case "DMRM":
            let dx = try payloadReader.readInt16()
            let dy = try payloadReader.readInt16()
            return .mouseRelative(dx: dx, dy: dy)
        case "DMWM":
            let xDelta = try payloadReader.readInt16()
            let yDelta = try payloadReader.readInt16()
            return .mouseWheel(xDelta: xDelta, yDelta: yDelta)
        case "DCLP":
            let id = try payloadReader.readUInt8()
            let seq = try payloadReader.readUInt32()
            let mark = try payloadReader.readUInt8()
            // 允许剪贴板数据使用完整控制帧容量。
            let data = try payloadReader.readData(maxLength: ProtocolConstants.maxMessageLength)
            return .clipboard(id: id, seqNum: seq, mark: mark, data: data)
        case "DINF":
            let x = try payloadReader.readUInt16()
            let y = try payloadReader.readUInt16()
            let w = try payloadReader.readUInt16()
            let h = try payloadReader.readUInt16()
            let warp = try payloadReader.readUInt16()
            let mx = try payloadReader.readUInt16()
            let my = try payloadReader.readUInt16()
            return .info(x: x, y: y, w: w, h: h, warp: warp, mx: mx, my: my)
        case "DSOP":
            let count = try payloadReader.readUInt32()
            var options: [UInt32] = []
            for _ in 0..<count {
                let v = try payloadReader.readUInt32()
                options.append(v)
            }
            return .setOptions(options: options)
        case "DFTR":
            let mark = try payloadReader.readUInt8()
            let data = try payloadReader.readData()
            return .fileTransfer(mark: mark, data: data)
        case "DDRG":
            let count = try payloadReader.readUInt16()
            let data = try payloadReader.readData()
            return .dragInfo(fileCount: count, data: data)
        case "DFCB":
            return .fileClipboard(data: try payloadReader.readData())
        case "EICV":
            let major = try payloadReader.readUInt16()
            let minor = try payloadReader.readUInt16()
            return .incompatible(major: major, minor: minor)
        case "EBSY":
            return .busy
        case "EUNK":
            return .unknown
        case "EBAD":
            return .bad
        case "CALV":
            return .keepAlive
        default:
            throw ProtocolError.unknownMessageCode(code)
        }
    }

    public func encodePayload() -> Data {
        let writer = ProtocolWriter()
        switch self {
        case .hello(let major, let minor):
            writer.writeRawBytes(Data("Barrier".utf8))
            writer.writeUInt16(major)
            writer.writeUInt16(minor)
        case .helloBack(let major, let minor, let clientName):
            writer.writeRawBytes(Data("Barrier".utf8))
            writer.writeUInt16(major)
            writer.writeUInt16(minor)
            writer.writeString(clientName)
        case .noOp:
            writer.writeRawBytes(Data("CNOP".utf8))
        case .close:
            writer.writeRawBytes(Data("CBYE".utf8))
        case .enter(let x, let y, let seqNum, let mask):
            writer.writeRawBytes(Data("CINN".utf8))
            writer.writeUInt16(x)
            writer.writeUInt16(y)
            writer.writeUInt32(seqNum)
            writer.writeUInt16(mask)
        case .leave:
            writer.writeRawBytes(Data("COUT".utf8))
        case .clipboardGrabbed(let id, let seqNum):
            writer.writeRawBytes(Data("CCLP".utf8))
            writer.writeUInt8(id)
            writer.writeUInt32(seqNum)
        case .screensaver(let on):
            writer.writeRawBytes(Data("CSEC".utf8))
            writer.writeUInt8(on)
        case .resetOptions:
            writer.writeRawBytes(Data("CROP".utf8))
        case .infoAck:
            writer.writeRawBytes(Data("CIAK".utf8))
        case .queryInfo:
            writer.writeRawBytes(Data("QINF".utf8))
        case .keyDown(let key, let mask, let button):
            writer.writeRawBytes(Data("DKDN".utf8))
            writer.writeUInt16(key)
            writer.writeUInt16(mask)
            writer.writeUInt16(button)
        case .keyRepeat(let key, let mask, let count, let button):
            writer.writeRawBytes(Data("DKRP".utf8))
            writer.writeUInt16(key)
            writer.writeUInt16(mask)
            writer.writeUInt16(count)
            writer.writeUInt16(button)
        case .keyUp(let key, let mask, let button):
            writer.writeRawBytes(Data("DKUP".utf8))
            writer.writeUInt16(key)
            writer.writeUInt16(mask)
            writer.writeUInt16(button)
        case .mouseDown(let button):
            writer.writeRawBytes(Data("DMDN".utf8))
            writer.writeUInt8(button)
        case .mouseUp(let button):
            writer.writeRawBytes(Data("DMUP".utf8))
            writer.writeUInt8(button)
        case .mouseMove(let x, let y):
            writer.writeRawBytes(Data("DMMV".utf8))
            writer.writeUInt16(x)
            writer.writeUInt16(y)
        case .mouseRelative(let dx, let dy):
            writer.writeRawBytes(Data("DMRM".utf8))
            writer.writeInt16(dx)
            writer.writeInt16(dy)
        case .mouseWheel(let xDelta, let yDelta):
            writer.writeRawBytes(Data("DMWM".utf8))
            writer.writeInt16(xDelta)
            writer.writeInt16(yDelta)
        case .clipboard(let id, let seqNum, let mark, let data):
            writer.writeRawBytes(Data("DCLP".utf8))
            writer.writeUInt8(id)
            writer.writeUInt32(seqNum)
            writer.writeUInt8(mark)
            writer.writeData(data)
        case .info(let x, let y, let w, let h, let warp, let mx, let my):
            writer.writeRawBytes(Data("DINF".utf8))
            writer.writeUInt16(x)
            writer.writeUInt16(y)
            writer.writeUInt16(w)
            writer.writeUInt16(h)
            writer.writeUInt16(warp)
            writer.writeUInt16(mx)
            writer.writeUInt16(my)
        case .setOptions(let options):
            writer.writeRawBytes(Data("DSOP".utf8))
            writer.writeUInt32(UInt32(options.count))
            for opt in options {
                writer.writeUInt32(opt)
            }
        case .fileTransfer(let mark, let data):
            writer.writeRawBytes(Data("DFTR".utf8))
            writer.writeUInt8(mark)
            writer.writeData(data)
        case .dragInfo(let fileCount, let data):
            writer.writeRawBytes(Data("DDRG".utf8))
            writer.writeUInt16(fileCount)
            writer.writeData(data)
        case .fileClipboard(let data):
            writer.writeRawBytes(Data("DFCB".utf8))
            writer.writeData(data)
        case .incompatible(let major, let minor):
            writer.writeRawBytes(Data("EICV".utf8))
            writer.writeUInt16(major)
            writer.writeUInt16(minor)
        case .busy:
            writer.writeRawBytes(Data("EBSY".utf8))
        case .unknown:
            writer.writeRawBytes(Data("EUNK".utf8))
        case .bad:
            writer.writeRawBytes(Data("EBAD".utf8))
        case .keepAlive:
            writer.writeRawBytes(Data("CALV".utf8))
        }
        return writer.data
    }

    public func encodeFramed() -> Data {
        let payload = encodePayload()
        var framed = Data()
        let len = UInt32(payload.count)
        framed.append(UInt8((len >> 24) & 0xFF))
        framed.append(UInt8((len >> 16) & 0xFF))
        framed.append(UInt8((len >> 8) & 0xFF))
        framed.append(UInt8(len & 0xFF))
        framed.append(payload)
        return framed
    }
}
