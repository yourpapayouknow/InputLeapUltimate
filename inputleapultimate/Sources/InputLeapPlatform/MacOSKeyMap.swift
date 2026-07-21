import Foundation
import CoreGraphics
import Carbon

public struct MacOSKeyMap {
    public static func keyIDToCGKeyCode(_ keyID: UInt16) -> CGKeyCode? {
        // Standard ASCII / Virtual Key Mappings
        switch keyID {
        case 0x0061, 0x0041: return 0x00 // A
        case 0x0062, 0x0042: return 0x0B // B
        case 0x0063, 0x0043: return 0x08 // C
        case 0x0064, 0x0044: return 0x02 // D
        case 0x0065, 0x0045: return 0x0E // E
        case 0x0066, 0x0046: return 0x03 // F
        case 0x0067, 0x0047: return 0x05 // G
        case 0x0068, 0x0048: return 0x04 // H
        case 0x0069, 0x0049: return 0x22 // I
        case 0x006A, 0x004A: return 0x26 // J
        case 0x006B, 0x004B: return 0x28 // K
        case 0x006C, 0x004C: return 0x25 // L
        case 0x006D, 0x004D: return 0x2E // M
        case 0x006E, 0x004E: return 0x2D // N
        case 0x006F, 0x004F: return 0x1F // O
        case 0x0070, 0x0050: return 0x23 // P
        case 0x0071, 0x0051: return 0x0C // Q
        case 0x0072, 0x0052: return 0x0F // R
        case 0x0073, 0x0053: return 0x01 // S
        case 0x0074, 0x0054: return 0x11 // T
        case 0x0075, 0x0055: return 0x20 // U
        case 0x0076, 0x0056: return 0x09 // V
        case 0x0077, 0x0057: return 0x0D // W
        case 0x0078, 0x0058: return 0x07 // X
        case 0x0079, 0x0059: return 0x10 // Y
        case 0x007A, 0x005A: return 0x06 // Z
        case 0x0030: return 0x1D // 0
        case 0x0031: return 0x12 // 1
        case 0x0032: return 0x13 // 2
        case 0x0033: return 0x14 // 3
        case 0x0034: return 0x15 // 4
        case 0x0035: return 0x17 // 5
        case 0x0036: return 0x16 // 6
        case 0x0037: return 0x1A // 7
        case 0x0038: return 0x1C // 8
        case 0x0039: return 0x19 // 9
        case 0x003D, 0x002B: return 0x18 // = +
        case 0x002D, 0x005F: return 0x1B // - _
        case 0x005D, 0x007D: return 0x1E // ] }
        case 0x005B, 0x007B: return 0x21 // [ {
        case 0x0027, 0x0022: return 0x27 // ' "
        case 0x003B, 0x003A: return 0x29 // ; :
        case 0x005C, 0x007C: return 0x2A // \ |
        case 0x002C, 0x003C: return 0x2B // , <
        case 0x002F, 0x003F: return 0x2C // / ?
        case 0x002E, 0x003E: return 0x2F // . >
        case 0x0060, 0x007E: return 0x32 // ` ~
        case 0xEF0D: return 0x24 // Return
        case 0xEF1B: return 0x35 // Escape
        case 0xEF08: return 0x33 // Backspace
        case 0xEF09: return 0x30 // Tab
        case 0x0020: return 0x31 // Space
        case 0xEF51: return 0x7B // Left Arrow
        case 0xEF52: return 0x7E // Up Arrow
        case 0xEF53: return 0x7C // Right Arrow
        case 0xEF54: return 0x7D // Down Arrow
        case 0xEFBE: return 0x7A // F1
        case 0xEFBF: return 0x78 // F2
        case 0xEFC0: return 0x63 // F3
        case 0xEFC1: return 0x76 // F4
        case 0xEFC2: return 0x60 // F5
        case 0xEFC3: return 0x61 // F6
        case 0xEFC4: return 0x62 // F7
        case 0xEFC5: return 0x64 // F8
        case 0xEFC6: return 0x65 // F9
        case 0xEFC7: return 0x6D // F10
        case 0xEFC8: return 0x67 // F11
        case 0xEFC9: return 0x6F // F12
        case 0xEFE1: return 0x38 // Left Shift
        case 0xEFE2: return 0x3C // Right Shift
        case 0xEFE3: return 0x3B // Left Control
        case 0xEFE4: return 0x3E // Right Control
        case 0xEFE9: return 0x3A // Left Option / Alt
        case 0xEFEA: return 0x3D // Right Option / Alt
        case 0xEFEB: return 0x37 // Left Command / Super
        case 0xEFEC: return 0x36 // Right Command / Super
        default:
            return nil
        }
    }

    public static func maskToCGEventFlags(_ mask: UInt16) -> CGEventFlags {
        var flags = CGEventFlags()
        if (mask & 0x0001) != 0 { flags.insert(.maskAlphaShift) }
        if (mask & 0x0002) != 0 { flags.insert(.maskShift) }
        if (mask & 0x0004) != 0 { flags.insert(.maskControl) }
        if (mask & 0x0008) != 0 { flags.insert(.maskAlternate) }
        if (mask & 0x0010) != 0 { flags.insert(.maskCommand) }
        return flags
    }
}
