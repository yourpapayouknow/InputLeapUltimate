import Foundation
import Testing
@testable import InputLeapProtocol

struct FileClipboardProtocolTests {
    @Test func testPortableOfferAndRequestWireRoundTrip() throws {
        let offerID = UUID(uuidString: "01234567-89AB-CDEF-0123-456789ABCDEF")!
        let itemID = UUID(uuidString: "AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE")!
        let item = try FileClipboardItem(
            id: itemID,
            name: "报告.pdf",
            kind: .file,
            size: 42,
            modifiedAtMilliseconds: 1_700_000_000_000
        )
        let offer = FileClipboardMessage.offer(
            try FileClipboardOffer(id: offerID, items: [item])
        )
        let request = FileClipboardMessage.request(
            try FileClipboardRequest(offerID: offerID, itemIDs: [itemID])
        )
        let cancel = FileClipboardMessage.cancel(
            try FileClipboardRequest(offerID: offerID, itemIDs: [itemID])
        )

        #expect(try FileClipboardMessage.decode(offer.encode()) == offer)
        #expect(try FileClipboardMessage.decode(request.encode()) == request)
        #expect(try FileClipboardMessage.decode(cancel.encode()) == cancel)

        let framed = Message.fileClipboard(data: try offer.encode()).encodeFramed()
        let filter = PacketStreamFilter()
        filter.append(framed)
        let packet = try filter.popNextPacket()
        let payload = try #require(packet)
        let decoded = try Message.decode(payload: payload)
        #expect(decoded == .fileClipboard(data: try offer.encode()))

        #expect(throws: FileClipboardProtocolError.invalidItemName) {
            try FileClipboardItem(id: UUID(), name: #"C:\source.txt"#, kind: .file, size: 1)
        }
    }

    @Test func testDirectoryOfferDeclaresPortableZIPPayload() throws {
        let item = try FileClipboardItem(
            id: UUID(),
            name: "Project",
            kind: .directory,
            size: 0,
            archiveFormat: .zip
        )
        let message = FileClipboardMessage.offer(
            try FileClipboardOffer(id: UUID(), items: [item])
        )

        #expect(try FileClipboardMessage.decode(message.encode()) == message)
        #expect(throws: FileClipboardProtocolError.invalidMessage) {
            try FileClipboardItem(
                id: UUID(),
                name: "Missing archive format",
                kind: .directory,
                size: 0
            )
        }
        #expect(throws: FileClipboardProtocolError.invalidMessage) {
            try FileClipboardItem(
                id: UUID(),
                name: "Unexpected archive.txt",
                kind: .file,
                size: 1,
                archiveFormat: .zip
            )
        }
    }
}
