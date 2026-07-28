import Foundation
import CoreGraphics
import AppKit

func inputLeapCoordinate(_ value: CGFloat) -> UInt16 {
    UInt16(min(max(0, value), CGFloat(UInt16.max)))
}

func macOSInjectedScrollWheelAxes(
    xDelta: Int16,
    yDelta: Int16
) -> (horizontal: Int32, vertical: Int32) {
    (-Int32(xDelta), Int32(yDelta))
}

public final class MacOSInputInjector {
    private var currentMousePosition: CGPoint
    private(set) var currentModifierFlags = CGEventFlags()

    public init() {
        self.currentMousePosition = CGEvent(source: nil)?.location ?? .zero
    }

    public func postMouseMove(x: UInt16, y: UInt16) {
        let point = CGPoint(x: CGFloat(x), y: CGFloat(y))
        currentMousePosition = point
        guard let event = CGEvent(mouseEventSource: nil, mouseType: .mouseMoved, mouseCursorPosition: point, mouseButton: .left) else { return }
        event.flags = currentModifierFlags
        event.post(tap: .cghidEventTap)
    }

    public func postMouseRelative(dx: Int16, dy: Int16) {
        let newX = currentMousePosition.x + CGFloat(dx)
        let newY = currentMousePosition.y + CGFloat(dy)
        postMouseMove(x: inputLeapCoordinate(newX), y: inputLeapCoordinate(newY))
    }

    public func postMouseDown(button: UInt8) {
        let mouseType: CGEventType
        let cgButton: CGMouseButton
        switch button {
        case 1:
            mouseType = .leftMouseDown
            cgButton = .left
        case 2:
            mouseType = .rightMouseDown
            cgButton = .right
        default:
            mouseType = .otherMouseDown
            cgButton = .center
        }
        guard let event = CGEvent(mouseEventSource: nil, mouseType: mouseType, mouseCursorPosition: currentMousePosition, mouseButton: cgButton) else { return }
        event.flags = currentModifierFlags
        event.post(tap: .cghidEventTap)
    }

    public func postMouseUp(button: UInt8) {
        let mouseType: CGEventType
        let cgButton: CGMouseButton
        switch button {
        case 1:
            mouseType = .leftMouseUp
            cgButton = .left
        case 2:
            mouseType = .rightMouseUp
            cgButton = .right
        default:
            mouseType = .otherMouseUp
            cgButton = .center
        }
        guard let event = CGEvent(mouseEventSource: nil, mouseType: mouseType, mouseCursorPosition: currentMousePosition, mouseButton: cgButton) else { return }
        event.flags = currentModifierFlags
        event.post(tap: .cghidEventTap)
    }

    public func postMouseWheel(xDelta: Int16, yDelta: Int16) {
        let axes = macOSInjectedScrollWheelAxes(xDelta: xDelta, yDelta: yDelta)
        guard let event = CGEvent(scrollWheelEvent2Source: nil, units: .pixel, wheelCount: 2, wheel1: axes.vertical, wheel2: axes.horizontal, wheel3: 0) else { return }
        event.flags = currentModifierFlags
        event.post(tap: .cghidEventTap)
    }

    public func postKeyDown(keyID: UInt16, mask: UInt16) {
        setModifierMask(mask)
        guard let keyCode = MacOSKeyMap.keyIDToCGKeyCode(keyID) else { return }
        guard let event = CGEvent(keyboardEventSource: nil, virtualKey: keyCode, keyDown: true) else { return }
        event.flags = currentModifierFlags
        event.post(tap: .cghidEventTap)
    }

    public func postKeyUp(keyID: UInt16, mask: UInt16) {
        setModifierMask(mask)
        guard let keyCode = MacOSKeyMap.keyIDToCGKeyCode(keyID) else { return }
        guard let event = CGEvent(keyboardEventSource: nil, virtualKey: keyCode, keyDown: false) else { return }
        event.flags = currentModifierFlags
        event.post(tap: .cghidEventTap)
    }

    public func setModifierMask(_ mask: UInt16) {
        currentModifierFlags = MacOSKeyMap.maskToCGEventFlags(mask)
    }

    public func releaseAllModifiers() {
        var flags = currentModifierFlags
        for (flag, keyCode) in [
            (CGEventFlags.maskCommand, CGKeyCode(0x37)),
            (.maskAlternate, CGKeyCode(0x3A)),
            (.maskControl, CGKeyCode(0x3B)),
            (.maskShift, CGKeyCode(0x38)),
        ] where flags.contains(flag) {
            flags.remove(flag)
            guard let event = CGEvent(keyboardEventSource: nil, virtualKey: keyCode, keyDown: false) else { continue }
            event.flags = flags
            event.post(tap: .cghidEventTap)
        }
        currentModifierFlags = currentModifierFlags.contains(.maskAlphaShift) ? .maskAlphaShift : []
    }
}
