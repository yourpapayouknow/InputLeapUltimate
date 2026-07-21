import Testing
import Foundation
@testable import InputLeapPlatform

struct PlatformTests {
    @Test func testKeyMapping() {
        #expect(MacOSKeyMap.keyIDToCGKeyCode(0x0061) == 0x00) // 'a' -> 0x00
        #expect(MacOSKeyMap.keyIDToCGKeyCode(0xEF0D) == 0x24) // Return -> 0x24
        #expect(MacOSKeyMap.keyIDToCGKeyCode(0xEF1B) == 0x35) // Escape -> 0x35
    }

    @Test func testPasteboardPayloadMarshalling() {
        let manager = MacOSPasteboardManager()
        let testString = "Hello InputLeap Swift!"
        let payload = manager.marshallTextPayload(testString)

        let unmarshalled = manager.unmarshallTextPayload(payload)
        #expect(unmarshalled == testString)
    }
}
