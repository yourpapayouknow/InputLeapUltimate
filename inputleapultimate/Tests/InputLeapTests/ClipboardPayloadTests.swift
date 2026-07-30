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
}
