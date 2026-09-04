import Foundation
import CoreGraphics
import Darwin

func inputLeapScrollWheelDelta(_ delta: Double, scrollSpeed: Double) -> Int16 {
    let speed = max(0, scrollSpeed)
    return Int16(clamping: Int(120 * (1 + speed) * delta / pow(10, speed)))
}

func inputLeapCursorDelta(from previous: CGPoint, to current: CGPoint) -> (x: CGFloat, y: CGFloat) {
    (current.x - previous.x, current.y - previous.y)
}

// 查找指定坐标最上层普通窗口的所属进程。
func inputLeapWindowOwner(
    at point: CGPoint,
    in windows: [[String: Any]]
) -> pid_t? {
    for window in windows {
        guard (window[kCGWindowLayer as String] as? NSNumber)?.intValue == 0,
              let boundsValue = window[kCGWindowBounds as String],
              CFGetTypeID(boundsValue as CFTypeRef) == CFDictionaryGetTypeID(),
              let boundsDictionary = boundsValue as? NSDictionary,
              let bounds = CGRect(dictionaryRepresentation: boundsDictionary),
              bounds.contains(point),
              let owner = window[kCGWindowOwnerPID as String] as? NSNumber else {
            continue
        }
        return owner.int32Value
    }
    return nil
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
    case mouseMovedOnPrimary(
        x: Int32,
        y: Int32,
        bounds: MacOSDisplayBounds,
        modifierMask: UInt16
    )
    case mouseMovedOnSecondary(deltaX: Int32, deltaY: Int32, modifierMask: UInt16)
    case mouseDown(button: UInt8, modifierMask: UInt16)
    case mouseUp(button: UInt8, modifierMask: UInt16)
    case mouseWheel(xDelta: Int16, yDelta: Int16, modifierMask: UInt16)
    case keyDown(keyID: UInt16?, modifierMask: UInt16, isRepeat: Bool)
    case keyUp(keyID: UInt16?, modifierMask: UInt16)
}

public enum MacOSCaptureDelivery: Equatable, Sendable {
    case passThrough
    case asynchronous
    case synchronous
}

// 决定事件是否需要等待远端路由结果。
public func inputLeapCaptureDelivery(
    for event: MacOSCapturedInputEvent,
    isOnScreen: Bool
) -> MacOSCaptureDelivery {
    guard isOnScreen else { return .synchronous }
    if case .mouseMovedOnPrimary = event { return .asynchronous }
    return .passThrough
}

public enum MacOSInputCaptureError: LocalizedError {
    case eventTapUnavailable

    public var errorDescription: String? {
        "InputLeap could not start the macOS input event tap. Check Accessibility permission."
    }
}

public final class MacOSInputCapture: @unchecked Sendable {
    public typealias EventHandler = (MacOSCapturedInputEvent, MacOSCaptureDelivery) -> Bool
    static let eventTapLocation: CGEventTapLocation = .cghidEventTap

    private var eventTap: CFMachPort?
    private var runLoopSource: CFRunLoopSource?
    private var handler: EventHandler?
    private var ownWindowClickActive = false
    private let screenStateLock = NSLock()
    private var isOnScreen = true
    private var cursorCenter = CGPoint.zero
    private var cursorPosition = CGPoint.zero
    private var fractionalDeltaX: CGFloat = 0
    private var fractionalDeltaY: CGFloat = 0

    public init() {}

    deinit {
        stop()
    }

    public func start(handler: @escaping EventHandler) throws {
        self.handler = handler
        guard eventTap == nil else { return }
        cursorPosition = CGEvent(source: nil)?.location ?? .zero
        let mainBounds = CGDisplayBounds(CGMainDisplayID())
        setScreenState(
            isOnScreen: true,
            cursorCenter: CGPoint(x: mainBounds.midX, y: mainBounds.midY)
        )

        let tap = CGEvent.tapCreate(
            tap: Self.eventTapLocation,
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
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .defaultMode)
        CGEvent.tapEnable(tap: tap, enable: true)
    }

    public func stop() {
        if !screenState().isOnScreen {
            enter()
        }
        if let source = runLoopSource {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .defaultMode)
        }
        if let eventTap {
            CFMachPortInvalidate(eventTap)
        }
        runLoopSource = nil
        eventTap = nil
        handler = nil
    }

    public func warpCursor(x: Int32, y: Int32) {
        let position = CGPoint(x: CGFloat(x), y: CGFloat(y))
        cursorPosition = position
        CGWarpMouseCursorPosition(position)
    }

    // 离开本机屏幕时断开物理鼠标与停放光标的位置关联。
    public func leave() {
        let mainBounds = CGDisplayBounds(CGMainDisplayID())
        setScreenState(
            isOnScreen: false,
            cursorCenter: CGPoint(x: mainBounds.midX, y: mainBounds.midY)
        )
        _ = CGDisplayHideCursor(CGMainDisplayID())
        _ = CGAssociateMouseAndMouseCursorPosition(0)
        _ = Self.setLocalEventsSuppressionInterval?(0.0001)
    }

    public func enter() {
        _ = CGDisplayShowCursor(CGMainDisplayID())
        _ = CGAssociateMouseAndMouseCursorPosition(1)
        _ = Self.setLocalEventsSuppressionInterval?(0)
        setScreenState(isOnScreen: true)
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

    // 捕获系统输入，同时完整放行落在本应用窗口内的点击。
    private func handle(type: CGEventType, event: CGEvent) -> Unmanaged<CGEvent>? {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let eventTap { CGEvent.tapEnable(tap: eventTap, enable: true) }
            return Unmanaged.passUnretained(event)
        }

        if Self.isMouseDown(type) {
            ownWindowClickActive = Self.isOwnWindow(at: event.location)
        }
        if ownWindowClickActive, Self.isMouseButton(type) {
            if Self.isMouseUp(type) {
                ownWindowClickActive = false
            }
            return Unmanaged.passUnretained(event)
        }

        let modifierMask = MacOSKeyMap.cgEventFlagsToMask(event.flags)
        let captured: MacOSCapturedInputEvent?
        let state = screenState()

        switch type {
        case .mouseMoved, .leftMouseDragged, .rightMouseDragged, .otherMouseDragged:
            let location = event.location
            let delta = inputLeapCursorDelta(from: cursorPosition, to: location)
            guard delta.x != 0 || delta.y != 0,
                  location.x != state.cursorCenter.x || location.x != state.cursorCenter.y else {
                return Unmanaged.passUnretained(event)
            }
            cursorPosition = location
            let bounds = Self.desktopBounds()
            if state.isOnScreen {
                captured = .mouseMovedOnPrimary(
                    x: Int32(clamping: Int(location.x)),
                    y: Int32(clamping: Int(location.y)),
                    bounds: bounds,
                    modifierMask: modifierMask
                )
            } else {
                warpCursor(
                    x: Int32(clamping: Int(state.cursorCenter.x)),
                    y: Int32(clamping: Int(state.cursorCenter.y))
                )
                guard !isBogusMotion(delta, bounds: bounds) else {
                    return Unmanaged.passUnretained(event)
                }
                fractionalDeltaX += delta.x
                fractionalDeltaY += delta.y
                let deltaX = Int32(clamping: Int(fractionalDeltaX))
                let deltaY = Int32(clamping: Int(fractionalDeltaY))
                fractionalDeltaX -= CGFloat(deltaX)
                fractionalDeltaY -= CGFloat(deltaY)
                captured = .mouseMovedOnSecondary(
                    deltaX: deltaX,
                    deltaY: deltaY,
                    modifierMask: modifierMask
                )
            }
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
        let delivery = inputLeapCaptureDelivery(for: captured, isOnScreen: state.isOnScreen)
        if delivery == .passThrough {
            return Unmanaged.passUnretained(event)
        }
        let handled = handler?(captured, delivery) == true
        switch type {
        case .mouseMoved, .leftMouseDragged, .rightMouseDragged, .otherMouseDragged:
            return Unmanaged.passUnretained(event)
        default:
            return handled ? nil : Unmanaged.passUnretained(event)
        }
    }

    // 读取事件钩子所需的线程安全屏幕状态。
    private func screenState() -> (isOnScreen: Bool, cursorCenter: CGPoint) {
        screenStateLock.lock()
        defer { screenStateLock.unlock() }
        return (isOnScreen, cursorCenter)
    }

    // 更新本机与远端屏幕切换状态。
    private func setScreenState(isOnScreen: Bool, cursorCenter: CGPoint? = nil) {
        screenStateLock.lock()
        self.isOnScreen = isOnScreen
        if let cursorCenter {
            self.cursorCenter = cursorCenter
        }
        screenStateLock.unlock()
    }

    private func isBogusMotion(
        _ delta: (x: CGFloat, y: CGFloat),
        bounds: MacOSDisplayBounds
    ) -> Bool {
        let zone: CGFloat = 10
        return -delta.x + zone > cursorCenter.x - CGFloat(bounds.x)
            || delta.x + zone > CGFloat(bounds.x + bounds.width) - cursorCenter.x
            || -delta.y + zone > cursorCenter.y - CGFloat(bounds.y)
            || delta.y + zone > CGFloat(bounds.y + bounds.height) - cursorCenter.y
    }

    private static let eventMask: CGEventMask = [
        CGEventType.mouseMoved,
        .leftMouseDown, .leftMouseUp, .leftMouseDragged,
        .rightMouseDown, .rightMouseUp, .rightMouseDragged,
        .otherMouseDown, .otherMouseUp, .otherMouseDragged,
        .scrollWheel,
        .keyDown, .keyUp, .flagsChanged,
    ].reduce(0) { $0 | (CGEventMask(1) << $1.rawValue) }

    private static let setLocalEventsSuppressionInterval:
        (@convention(c) (CFTimeInterval) -> CGError)? = {
        guard let framework = dlopen(
            "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics",
            RTLD_LAZY
        ), let symbol = dlsym(framework, "CGSetLocalEventsSuppressionInterval") else {
            return nil
        }
        return unsafeBitCast(
            symbol,
            to: (@convention(c) (CFTimeInterval) -> CGError).self
        )
    }()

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

    // 判断点击坐标是否属于当前应用最上层的普通窗口。
    private static func isOwnWindow(at point: CGPoint) -> Bool {
        guard let windows = CGWindowListCopyWindowInfo(
            [.optionOnScreenOnly, .excludeDesktopElements],
            kCGNullWindowID
        ) as? [[String: Any]] else {
            return false
        }
        return inputLeapWindowOwner(at: point, in: windows) == getpid()
    }

    // 判断事件是否为任意鼠标按键事件。
    private static func isMouseButton(_ type: CGEventType) -> Bool {
        isMouseDown(type) || isMouseUp(type)
    }

    // 判断事件是否为鼠标按下。
    private static func isMouseDown(_ type: CGEventType) -> Bool {
        type == .leftMouseDown || type == .rightMouseDown || type == .otherMouseDown
    }

    // 判断事件是否为鼠标抬起。
    private static func isMouseUp(_ type: CGEventType) -> Bool {
        type == .leftMouseUp || type == .rightMouseUp || type == .otherMouseUp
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
