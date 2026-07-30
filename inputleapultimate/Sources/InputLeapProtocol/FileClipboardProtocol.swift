import Foundation

public let inputLeapProtocolMajorVersion: UInt16 = 1
public let inputLeapProtocolMinorVersion: UInt16 = 8
public let minimumFileClipboardProtocolMinorVersion: UInt16 = 7
public let legacyNativeClipboardProtocolMinorVersion: UInt16 = 7
public let atomicFileClipboardProtocolMinorVersion: UInt16 = 8
public let fileClipboardProtocolVersion: UInt8 = 1

public enum FileClipboardProtocolError: Error, Equatable {
    case invalidVersion
    case invalidMessage
    case invalidIdentifier
    case invalidItemName
    case tooManyItems
}

public enum FileClipboardItemKind: String, Equatable, Sendable {
    case file
    case directory
}

public enum FileClipboardArchiveFormat: String, Equatable, Sendable {
    case zip
}

public struct FileClipboardItem: Equatable, Sendable {
    public let id: UUID
    public let name: String
    public let kind: FileClipboardItemKind
    public let size: UInt64
    public let modifiedAtMilliseconds: Int64?
    public let archiveFormat: FileClipboardArchiveFormat?

    public init(
        id: UUID,
        name: String,
        kind: FileClipboardItemKind,
        size: UInt64,
        modifiedAtMilliseconds: Int64? = nil,
        archiveFormat: FileClipboardArchiveFormat? = nil
    ) throws {
        guard !name.isEmpty,
              name != ".",
              name != "..",
              name.utf8.count <= 1_024,
              !name.contains("/"),
              !name.contains("\\"),
              !name.contains("\0") else {
            throw FileClipboardProtocolError.invalidItemName
        }
        guard (kind == .directory) == (archiveFormat == .zip) else {
            throw FileClipboardProtocolError.invalidMessage
        }
        self.id = id
        self.name = name
        self.kind = kind
        self.size = size
        self.modifiedAtMilliseconds = modifiedAtMilliseconds
        self.archiveFormat = archiveFormat
    }
}

public struct FileClipboardOffer: Equatable, Sendable {
    public let id: UUID
    public let items: [FileClipboardItem]

    public init(id: UUID, items: [FileClipboardItem]) throws {
        guard !items.isEmpty else { throw FileClipboardProtocolError.invalidMessage }
        guard items.count <= 256 else { throw FileClipboardProtocolError.tooManyItems }
        guard Set(items.map(\.id)).count == items.count else {
            throw FileClipboardProtocolError.invalidIdentifier
        }
        self.id = id
        self.items = items
    }
}

public struct FileClipboardRequest: Equatable, Sendable {
    public let offerID: UUID
    public let itemIDs: [UUID]

    public init(offerID: UUID, itemIDs: [UUID]) throws {
        guard !itemIDs.isEmpty else { throw FileClipboardProtocolError.invalidMessage }
        guard itemIDs.count <= 256 else { throw FileClipboardProtocolError.tooManyItems }
        guard Set(itemIDs).count == itemIDs.count else {
            throw FileClipboardProtocolError.invalidIdentifier
        }
        self.offerID = offerID
        self.itemIDs = itemIDs
    }
}

public enum FileClipboardMessage: Equatable, Sendable {
    case offer(FileClipboardOffer)
    case request(FileClipboardRequest)
    case cancel(FileClipboardRequest)

    private static let maximumEncodedSize = 256 * 1_024

    public func encode() throws -> Data {
        let wire: WireMessage
        switch self {
        case .offer(let offer):
            wire = WireMessage(
                version: fileClipboardProtocolVersion,
                type: "offer",
                offerID: offer.id,
                items: offer.items.map(WireItem.init),
                itemIDs: nil
            )
        case .request(let request):
            wire = WireMessage(
                version: fileClipboardProtocolVersion,
                type: "request",
                offerID: request.offerID,
                items: nil,
                itemIDs: request.itemIDs
            )
        case .cancel(let request):
            wire = WireMessage(
                version: fileClipboardProtocolVersion,
                type: "cancel",
                offerID: request.offerID,
                items: nil,
                itemIDs: request.itemIDs
            )
        }
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        let data = try encoder.encode(wire)
        guard data.count <= Self.maximumEncodedSize else {
            throw FileClipboardProtocolError.tooManyItems
        }
        return data
    }

    public static func decode(_ data: Data) throws -> Self {
        guard data.count <= maximumEncodedSize else {
            throw FileClipboardProtocolError.tooManyItems
        }
        let wire = try JSONDecoder().decode(WireMessage.self, from: data)
        guard wire.version == fileClipboardProtocolVersion else {
            throw FileClipboardProtocolError.invalidVersion
        }
        switch wire.type {
        case "offer":
            guard let wireItems = wire.items, wire.itemIDs == nil else {
                throw FileClipboardProtocolError.invalidMessage
            }
            let items = try wireItems.map { try $0.item() }
            return .offer(try FileClipboardOffer(id: wire.offerID, items: items))
        case "request", "cancel":
            guard wire.items == nil, let itemIDs = wire.itemIDs else {
                throw FileClipboardProtocolError.invalidMessage
            }
            let request = try FileClipboardRequest(offerID: wire.offerID, itemIDs: itemIDs)
            return wire.type == "request" ? .request(request) : .cancel(request)
        default:
            throw FileClipboardProtocolError.invalidMessage
        }
    }
}

private struct WireMessage: Codable {
    let version: UInt8
    let type: String
    let offerID: UUID
    let items: [WireItem]?
    let itemIDs: [UUID]?
}

private struct WireItem: Codable {
    let id: UUID
    let name: String
    let kind: String
    let size: UInt64
    let modifiedAtMilliseconds: Int64?
    let archiveFormat: String?

    init(_ item: FileClipboardItem) {
        id = item.id
        name = item.name
        kind = item.kind.rawValue
        size = item.size
        modifiedAtMilliseconds = item.modifiedAtMilliseconds
        archiveFormat = item.archiveFormat?.rawValue
    }

    func item() throws -> FileClipboardItem {
        guard let kind = FileClipboardItemKind(rawValue: kind) else {
            throw FileClipboardProtocolError.invalidMessage
        }
        let parsedArchiveFormat: FileClipboardArchiveFormat?
        if let archiveFormat {
            guard let value = FileClipboardArchiveFormat(rawValue: archiveFormat) else {
                throw FileClipboardProtocolError.invalidMessage
            }
            parsedArchiveFormat = value
        } else {
            parsedArchiveFormat = nil
        }
        return try FileClipboardItem(
            id: id,
            name: name,
            kind: kind,
            size: size,
            modifiedAtMilliseconds: modifiedAtMilliseconds,
            archiveFormat: parsedArchiveFormat
        )
    }
}
