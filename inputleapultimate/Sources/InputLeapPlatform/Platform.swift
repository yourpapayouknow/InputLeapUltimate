import Foundation
import AppKit

public struct PlatformUtils {
    public static func checkAccessibilityPermissions() -> Bool {
        return AXIsProcessTrusted()
    }
}
