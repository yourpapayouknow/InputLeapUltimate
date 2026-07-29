import Foundation
import CoreGraphics

func inputLeapScrollWheelDelta(_ delta: Double, scrollSpeed: Double) -> Int16 {
    let speed = max(0, scrollSpeed)
    return Int16(clamping: Int(120 * (1 + speed) * delta / pow(10, speed)))
}

func inputLeapShouldPassCursorLockEvent(
    _ type: CGEventType,
    handled: Bool,
    cursorLockActive: Bool
) -> Bool {
    guard handled, cursorLockActive else { return false }
    switch type {
    case .mouseMoved, .leftMouseDragged, .rightMouseDragged, .otherMouseDragged:
        return true
    default:
        return false
    }
}

public struct MacOSDisplayBounds: Equatable, Sendable {
    public let x: Int32
    public let y: Int32
    public let width: Int32
    public let height: Int32

    public init(x: Int32, y: Int32, width: Int32, height: Int32) {
        self.x = x
        self.y = y
        self.width = width
        self.height = height
    }
}

public enum MacOSCapturedInputEvent: Equatable, Sendable {
    case mouseMoved(
        x: Int32,
        y: Int32,
        deltaX: Int32,
        deltaY: Int32,
        bounds: MacOSDisplayBounds,
        modifierMask: UInt16
    )
    case mouseDown(button: UInt8, modifierMask: UInt16)
    case mouseUp(button: UInt8, modifierMask: UInt16)
    case mouseWheel(xDelta: Int16, yDelta: Int16, modifierMask: UInt16)
    case keyDown(keyID: UInt16?, modifierMask: UInt16, isRepeat: Bool)
    case keyUp(keyID: UInt16?, modifierMask: UInt16)
}

public enum MacOSInputCaptureError: LocalizedError {
    case eventTapUnavailable

    public var errorDescription: String? {
        "InputLeap could not start the macOS input event tap. Check Accessibility permission."
    }
}

public final class MacOSInputCapture: @unchecked Sendable {
    public typealias EventHandler = (MacOSCapturedInputEvent) -> Bool

    private var eventTap: CFMachPort?
    private var runLoopSource: CFRunLoopSource?
    private var handler: EventHandler?
    private var cursorLocked = false
    private var cursorLockPosition = CGPoint.zero

    public init() {}

    deinit {
        stop()
    }

    public func start(handler: @escaping EventHandler) throws {
        self.handler = handler
        guard eventTap == nil else { return }

        let tap = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: .defaultTap,
            eventsOfInterest: Self.eventMask,
            callback: { _, type, event, userInfo in
                guard let userInfo else { return Unmanaged.passUnretained(event) }
                let capture = Unmanaged<MacOSInputCapture>.fromOpaque(userInfo).takeUnretainedValue()
                return capture.handle(type: type, event: event)
            },
            userInfo: Unmanaged.passUnretained(self).toOpaque()
        )
        guard let tap else {
            self.handler = nil
            throw MacOSInputCaptureError.eventTapUnavailable
        }

        let source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0)
        eventTap = tap
        runLoopSource = source
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
    }

    public func stop() {
        unlockCursorForLocalScreen()
        if let source = runLoopSource {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes)
        }
        if let eventTap {
            CFMachPortInvalidate(eventTap)
        }
        runLoopSource = nil
        eventTap = nil
        handler = nil
    }

    public func warpCursor(x: Int32, y: Int32) {
        CGWarpMouseCursorPosition(CGPoint(x: CGFloat(x), y: CGFloat(y)))
    }

    public func lockCursorForRemoteScreen() {
        guard !cursorLocked else { return }
        let bounds = Self.desktopBounds()
        cursorLockPosition = CGPoint(
            x: CGFloat(bounds.x + bounds.width / 2),
            y: CGFloat(bounds.y + bounds.height / 2)
        )
        cursorLocked = true
        _ = CGDisplayHideCursor(CGMainDisplayID())
        _ = CGAssociateMouseAndMouseCursorPosition(1)
        CGWarpMouseCursorPosition(cursorLockPosition)
    }

    public func unlockCursorForLocalScreen() {
        guard cursorLocked else { return }
        cursorLocked = false
        _ = CGDisplayShowCursor(CGMainDisplayID())
        _ = CGAssociateMouseAndMouseCursorPosition(1)
    }

    public static func desktopBounds() -> MacOSDisplayBounds {
        var displayCount: UInt32 = 0
        guard CGGetActiveDisplayList(0, nil, &displayCount) == .success, displayCount > 0 else {
            let bounds = CGDisplayBounds(CGMainDisplayID())
            return makeDisplayBounds(bounds)
        }

        var displays = [CGDirectDisplayID](repeating: 0, count: Int(displayCount))
        let result = displays.withUnsafeMutableBufferPointer {
            CGGetActiveDisplayList(displayCount, $0.baseAddress, &displayCount)
        }
        guard result == .success else {
            return makeDisplayBounds(CGDisplayBounds(CGMainDisplayID()))
        }

        let desktop = displays.prefix(Int(displayCount)).reduce(CGRect.null) {
            $0.union(CGDisplayBounds($1))
        }
        return makeDisplayBounds(desktop)
    }

    private func handle(type: CGEventType, event: CGEvent) -> Unmanaged<CGEvent>? {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let eventTap { CGEvent.tapEnable(tap: eventTap, enable: true) }
            return Unmanaged.passUnretained(event)
        }

        let modifierMask = MacOSKeyMap.cgEventFlagsToMask(event.flags)
        let captured: MacOSCapturedInputEvent?

        switch type {
        case .mouseMoved, .leftMouseDragged, .rightMouseDragged, .otherMouseDragged:
            let location = event.location
            captured = .mouseMoved(
                x: Int32(clamping: Int(location.x.rounded())),
                y: Int32(clamping: Int(location.y.rounded())),
                deltaX: Int32(clamping: event.getIntegerValueField(.mouseEventDeltaX)),
                deltaY: Int32(clamping: event.getIntegerValueField(.mouseEventDeltaY)),
                bounds: Self.desktopBounds(),
                modifierMask: modifierMask
            )
        case .leftMouseDown, .rightMouseDown, .otherMouseDown:
            captured = .mouseDown(button: Self.buttonID(for: type, event: event), modifierMask: modifierMask)
        case .leftMouseUp, .rightMouseUp, .otherMouseUp:
            captured = .mouseUp(button: Self.buttonID(for: type, event: event), modifierMask: modifierMask)
        case .scrollWheel:
            let scrollSpeed = Self.scrollSpeed
            captured = .mouseWheel(
                xDelta: inputLeapScrollWheelDelta(
                    event.getDoubleValueField(.scrollWheelEventFixedPtDeltaAxis2),
                    scrollSpeed: scrollSpeed
                ),
                yDelta: inputLeapScrollWheelDelta(
                    event.getDoubleValueField(.scrollWheelEventFixedPtDeltaAxis1),
                    scrollSpeed: scrollSpeed
                ),
                modifierMask: modifierMask
            )
        case .keyDown:
            let keyCode = CGKeyCode(event.getIntegerValueField(.keyboardEventKeycode))
            captured = .keyDown(
                keyID: MacOSKeyMap.cgKeyCodeToKeyID(keyCode),
                modifierMask: modifierMask,
                isRepeat: event.getIntegerValueField(.keyboardEventAutorepeat) != 0
            )
        case .keyUp:
            let keyCode = CGKeyCode(event.getIntegerValueField(.keyboardEventKeycode))
            captured = .keyUp(keyID: MacOSKeyMap.cgKeyCodeToKeyID(keyCode), modifierMask: modifierMask)
        case .flagsChanged:
            let keyCode = CGKeyCode(event.getIntegerValueField(.keyboardEventKeycode))
            let keyID = MacOSKeyMap.cgKeyCodeToKeyID(keyCode)
            if let flag = Self.modifierFlag(for: keyCode), event.flags.contains(flag) {
                captured = .keyDown(keyID: keyID, modifierMask: modifierMask, isRepeat: false)
            } else {
                captured = .keyUp(keyID: keyID, modifierMask: modifierMask)
            }
        default:
            captured = nil
        }

        guard let captured else {
            return Unmanaged.passUnretained(event)
        }
        let cursorWasLocked = cursorLocked
        let handled = handler?(captured) == true
        guard handled else { return Unmanaged.passUnretained(event) }
        if inputLeapShouldPassCursorLockEvent(
            type,
            handled: handled,
            cursorLockActive: cursorWasLocked || cursorLocked
        ) {
            if cursorLocked {
                CGWarpMouseCursorPosition(cursorLockPosition)
            }
            return Unmanaged.passUnretained(event)
        }
        return nil
    }

    private static let eventMask: CGEventMask = [
        CGEventType.mouseMoved,
        .leftMouseDown, .leftMouseUp, .leftMouseDragged,
        .rightMouseDown, .rightMouseUp, .rightMouseDragged,
        .otherMouseDown, .otherMouseUp, .otherMouseDragged,
        .scrollWheel,
        .keyDown, .keyUp, .flagsChanged,
    ].reduce(0) { $0 | (CGEventMask(1) << $1.rawValue) }

    private static var scrollSpeed: Double {
        guard let value = CFPreferencesCopyValue(
            "com.apple.scrollwheel.scaling" as CFString,
            kCFPreferencesAnyApplication,
            kCFPreferencesCurrentUser,
            kCFPreferencesAnyHost
        ) as? NSNumber else {
            return 0
        }
        return max(0, value.doubleValue)
    }

    private static func buttonID(for type: CGEventType, event: CGEvent) -> UInt8 {
        switch type {
        case .leftMouseDown, .leftMouseUp: return 1
        case .rightMouseDown, .rightMouseUp: return 2
        default:
            return UInt8(clamping: event.getIntegerValueField(.mouseEventButtonNumber) + 1)
        }
    }

    private static func modifierFlag(for keyCode: CGKeyCode) -> CGEventFlags? {
        switch keyCode {
        case 0x38, 0x3C: return .maskShift
        case 0x3B, 0x3E: return .maskControl
        case 0x3A, 0x3D: return .maskAlternate
        case 0x37, 0x36: return .maskCommand
        case 0x39: return .maskAlphaShift
        default: return nil
        }
    }

    private static func makeDisplayBounds(_ bounds: CGRect) -> MacOSDisplayBounds {
        MacOSDisplayBounds(
            x: Int32(clamping: Int(bounds.minX.rounded())),
            y: Int32(clamping: Int(bounds.minY.rounded())),
            width: Int32(clamping: Int(bounds.width.rounded())),
            height: Int32(clamping: Int(bounds.height.rounded()))
        )
    }
}
