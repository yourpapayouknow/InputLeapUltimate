import Foundation
import AppKit
@preconcurrency import ApplicationServices

public struct PlatformUtils {
    public static func checkAccessibilityPermissions() -> Bool {
        return AXIsProcessTrusted()
    }

    public static func requestAccessibilityPermissions() -> Bool {
        let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
        return AXIsProcessTrustedWithOptions(options)
    }
}
