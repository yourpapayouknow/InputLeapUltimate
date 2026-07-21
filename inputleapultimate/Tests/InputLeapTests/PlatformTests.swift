import Testing
import Foundation
import CoreGraphics
@testable import InputLeapPlatform

struct PlatformTests {
    @Test func testKeyMapping() {
        #expect(MacOSKeyMap.keyIDToCGKeyCode(0x0061) == 0x00) // 'a' -> 0x00
        #expect(MacOSKeyMap.keyIDToCGKeyCode(0xEF0D) == 0x24) // Return -> 0x24
        #expect(MacOSKeyMap.keyIDToCGKeyCode(0xEF1B) == 0x35) // Escape -> 0x35
    }

    @Test func testMouseModifierStateTracksKeyMasks() {
        let injector = MacOSInputInjector()

        injector.updateModifierMask(0x001a)
        #expect(injector.currentModifierFlags == [.maskShift, .maskAlternate, .maskCommand])

        injector.updateModifierMask(0)
        #expect(injector.currentModifierFlags.isEmpty)
    }

    @Test func testPasteboardPayloadMarshalling() {
        let manager = MacOSPasteboardManager()
        let testString = "Hello InputLeap Swift!"
        let payload = manager.marshallTextPayload(testString)

        let unmarshalled = manager.unmarshallTextPayload(payload)
        #expect(unmarshalled == testString)
    }

    @Test func testPasteboardRejectsOddLengthUTF16() {
        let payload = Data([
            0, 0, 0, 1,
            0, 0, 0, 2,
            0, 0, 0, 3,
            0, 65, 0,
        ])

        #expect(MacOSPasteboardManager().unmarshallTextPayload(payload) == nil)
    }

    @Test func testNetworkInterfaceAddressesAreNumericAndUnique() {
        let addresses = MacOSNetworkInterfaces.ipAddresses()
        #expect(addresses == addresses.sorted())
        #expect(Set(addresses).count == addresses.count)
        #expect(!addresses.contains("127.0.0.1"))
        #expect(!addresses.contains("::1"))
        #expect(addresses.allSatisfy { !$0.contains(":") })
    }
}
