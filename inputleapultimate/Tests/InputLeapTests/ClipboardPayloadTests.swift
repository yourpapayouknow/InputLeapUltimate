import Foundation
import Testing
@testable import InputLeapProtocol

struct ClipboardPayloadTests {
    @Test func testOriginalTextFormatIsByteExact() {
        #expect(
            ClipboardPayload.encodeText("Hi") == Data([
                0, 0, 0, 1,
                0, 0, 0, 0,
                0, 0, 0, 2,
                72, 105,
            ])
        )
    }

    @Test func testOriginalTextRoundTrip() {
        let payload = ClipboardPayload.encodeText("Hello InputLeap")
        #expect(ClipboardPayload.decodeText(payload) == "Hello InputLeap")
    }

    @Test func testUnknownFormatsAreSkipped() {
        let payload = Data([
            0, 0, 0, 2,
            73, 76, 70, 67,
            0, 0, 0, 1,
            1,
            0, 0, 0, 0,
            0, 0, 0, 5,
            72, 101, 108, 108, 111,
        ])

        #expect(ClipboardPayload.decodeText(payload) == "Hello")
    }

    @Test func testLegacyNativeFormatRequiresExplicitOptIn() {
        let payload = ClipboardPayload.encodeText("Legacy", useLegacyNativeFormat: true)

        #expect(ClipboardPayload.decodeText(payload) == nil)
        #expect(
            ClipboardPayload.decodeText(payload, allowLegacyNativeFormat: true) == "Legacy"
        )
    }

    @Test func testMalformedPayloadIsRejected() {
        let payload = Data([
            0, 0, 0, 1,
            0, 0, 0, 0,
            0, 0, 0, 4,
            65,
        ])

        #expect(ClipboardPayload.decodeText(payload) == nil)
    }

    @Test func testFileOfferTravelsInsideAtomicSnapshot() throws {
        let offer = try FileClipboardOffer(
            id: UUID(uuidString: "01234567-89AB-CDEF-0123-456789ABCDEF")!,
            items: [
                try FileClipboardItem(
                    id: UUID(uuidString: "AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE")!,
                    name: "source.txt",
                    kind: .file,
                    size: 12
                ),
            ]
        )
        let snapshot = ClipboardSnapshot(text: "source.txt", fileOffer: offer)
        let payload = try ClipboardPayload.encode(snapshot)
        let reader = ProtocolReader(data: payload)

        #expect(try reader.readUInt32() == 2)
        #expect(try reader.readUInt32() == ClipboardPayload.textFormat)
        #expect(try reader.readData() == Data("source.txt".utf8))
        #expect(try reader.readUInt32() == ClipboardPayload.fileOfferFormat)
        #expect(
            try FileClipboardMessage.decode(reader.readData()) == .offer(offer)
        )
        #expect(ClipboardPayload.decode(payload) == snapshot)
    }

    @Test func testImageFormatsRoundTripWithoutConflictingWithLegacyText() throws {
        let bitmap = ClipboardImage.bitmap(Data([40, 0, 0, 0, 1, 2, 3]))
        let png = ClipboardImage.png(Data([137, 80, 78, 71]))

        #expect(
            ClipboardPayload.decode(
                try ClipboardPayload.encode(ClipboardSnapshot(image: bitmap))
            )?.image == bitmap
        )
        #expect(
            ClipboardPayload.decode(
                try ClipboardPayload.encode(ClipboardSnapshot(image: png))
            )?.image == png
        )
        #expect(
            ClipboardPayload.decode(
                ClipboardPayload.encodeText("Legacy", useLegacyNativeFormat: true),
                allowLegacyNativeFormat: true
            )?.text == "Legacy"
        )
    }

    // 验证剪贴板图像可超过普通列表的一兆字节限制。
    @Test func testImageCanUseControlFrameCapacity() throws {
        let image = ClipboardImage.png(Data(
            repeating: 0xA5,
            count: Int(ProtocolConstants.maxListLength) + 1
        ))
        let clipboardData = try ClipboardPayload.encode(ClipboardSnapshot(image: image))
        let message = Message.clipboard(id: 0, seqNum: 1, mark: 0, data: clipboardData)
        let decoded = try Message.decode(payload: message.encodePayload())

        guard case .clipboard(_, _, _, let received) = decoded else {
            Issue.record("Large clipboard message was not decoded")
            return
        }
        #expect(ClipboardPayload.decode(received)?.image == image)
    }
}
