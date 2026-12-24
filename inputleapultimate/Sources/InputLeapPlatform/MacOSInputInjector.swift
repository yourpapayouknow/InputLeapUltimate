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

/* 多显示器逻辑布局：每块屏按行列切分映射到协议包围盒的对应单元，避免混合高度多屏出现空白死区。 */
public struct MacOSDisplayLayout: Equatable, Sendable {
    public struct Cell: Equatable, Sendable {
        public let logicalX: Int32
        public let logicalY: Int32
        public let logicalW: Int32
        public let logicalH: Int32
        public let physicalX: Int32
        public let physicalY: Int32
        public let physicalW: Int32
        public let physicalH: Int32
    }

    public let originX: Int32
    public let originY: Int32
    public let width: Int32
    public let height: Int32
    public let cells: [Cell]

    public init(originX: Int32, originY: Int32, width: Int32, height: Int32, cells: [Cell]) {
        self.originX = originX
        self.originY = originY
        self.width = max(1, width)
        self.height = max(1, height)
        self.cells = cells
    }

    public static func single(_ bounds: MacOSDisplayBounds) -> MacOSDisplayLayout {
        MacOSDisplayLayout(
            originX: bounds.x,
            originY: bounds.y,
            width: bounds.width,
            height: bounds.height,
            cells: [
                Cell(
                    logicalX: 0, logicalY: 0,
                    logicalW: max(1, bounds.width), logicalH: max(1, bounds.height),
                    physicalX: bounds.x, physicalY: bounds.y,
                    physicalW: max(1, bounds.width), physicalH: max(1, bounds.height)
                ),
            ]
        )
    }

    public static func current() -> MacOSDisplayLayout {
        let screens = macOSScreens()
        guard let first = screens.first else {
            return .single(MacOSInputCapture.desktopBounds())
        }
        var minX = first.midX - first.width / 2
        var minY = first.midY - first.height / 2
        var maxX = minX + first.width
        var maxY = minY + first.height
        for screen in screens.dropFirst() {
            let x = screen.midX - screen.width / 2
            let y = screen.midY - screen.height / 2
            minX = min(minX, x)
            minY = min(minY, y)
            maxX = max(maxX, x + screen.width)
            maxY = max(maxY, y + screen.height)
        }
        let width = Int32(max(1, maxX - minX))
        let height = Int32(max(1, maxY - minY))
        let rects = screens.map { screen -> (Int32, Int32, Int32, Int32) in
            let x = screen.minX
            let y = screen.minY
            return (Int32(x), Int32(y), Int32(max(1, screen.width)), Int32(max(1, screen.height)))
        }
        if rects.count <= 1 {
            return .single(MacOSDisplayBounds(
                x: Int32(minX), y: Int32(minY), width: width, height: height
            ))
        }
        return build(originX: Int32(minX), originY: Int32(minY), width: width, height: height, rects: rects)
    }

    static func build(
        originX: Int32,
        originY: Int32,
        width: Int32,
        height: Int32,
        rects: [(Int32, Int32, Int32, Int32)]
    ) -> MacOSDisplayLayout {
        var columns: [(Int32, Int32, Int32)] = []
        for (x, _, w, _) in rects {
            let right = x + w
            if let index = columns.firstIndex(where: { x < $0.1 && right > $0.0 }) {
                columns[index].0 = min(columns[index].0, x)
                columns[index].1 = max(columns[index].1, right)
                columns[index].2 = max(columns[index].2, w)
            } else {
                columns.append((x, right, w))
            }
        }
        columns.sort { $0.0 < $1.0 }
        var rows: [(Int32, Int32, Int32)] = []
        for (_, y, _, h) in rects {
            let bottom = y + h
            if let index = rows.firstIndex(where: { y < $0.1 && bottom > $0.0 }) {
                rows[index].0 = min(rows[index].0, y)
                rows[index].1 = max(rows[index].1, bottom)
                rows[index].2 = max(rows[index].2, h)
            } else {
                rows.append((y, bottom, h))
            }
        }
        rows.sort { $0.0 < $1.0 }
        let columnRanges = splitAxis(columns.map { $0.2 }, total: width)
        let rowRanges = splitAxis(rows.map { $0.2 }, total: height)
        var cells: [Cell] = []
        for (x, y, w, h) in rects {
            let column = columns.firstIndex(where: { x < $0.1 && x + w > $0.0 }) ?? 0
            let row = rows.firstIndex(where: { y < $0.1 && y + h > $0.0 }) ?? 0
            let (lx, lw) = columnRanges[column]
            let (ly, lh) = rowRanges[row]
            cells.append(Cell(
                logicalX: lx, logicalY: ly,
                logicalW: max(1, lw), logicalH: max(1, lh),
                physicalX: x, physicalY: y,
                physicalW: max(1, w), physicalH: max(1, h)
            ))
        }
        return MacOSDisplayLayout(
            originX: originX, originY: originY,
            width: width, height: height,
            cells: cells
        )
    }

    public func physicalPoint(x: UInt16, y: UInt16) -> CGPoint {
        let px = CGFloat(min(max(0, Int32(clamping: Int(x))), width - 1))
        let py = CGFloat(min(max(0, Int32(clamping: Int(y))), height - 1))
        guard let cell = cells.first(where: {
            px >= CGFloat($0.logicalX) && px < CGFloat($0.logicalX + $0.logicalW)
                && py >= CGFloat($0.logicalY) && py < CGFloat($0.logicalY + $0.logicalH)
        }) ?? cells.first else {
            return CGPoint(x: px, y: py)
        }
        let localX = px - CGFloat(cell.logicalX)
        let localY = py - CGFloat(cell.logicalY)
        let scaledX = scaleAxis(localX, logical: cell.logicalW, physical: cell.physicalW)
        let scaledY = scaleAxis(localY, logical: cell.logicalH, physical: cell.physicalH)
        return CGPoint(
            x: CGFloat(cell.physicalX) + scaledX,
            y: CGFloat(cell.physicalY) + scaledY
        )
    }

    private func scaleAxis(_ local: CGFloat, logical: Int32, physical: Int32) -> CGFloat {
        guard logical > 1 else { return 0 }
        let value = local * CGFloat(physical - 1) / CGFloat(logical - 1)
        return min(max(0, value.rounded()), CGFloat(physical - 1))
    }
}

private func macOSScreens() -> [CGRect] {
    var count: UInt32 = 0
    guard CGGetActiveDisplayList(0, nil, &count) == .success, count > 0 else { return [] }
    var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
    let result = ids.withUnsafeMutableBufferPointer {
        CGGetActiveDisplayList(count, $0.baseAddress, &count)
    }
    guard result == .success else { return [] }
    return ids.prefix(Int(count)).map { CGDisplayBounds($0) }
}

private func splitAxis(_ sizes: [Int32], total: Int32) -> [(Int32, Int32)] {
    let count = max(1, sizes.count)
    let total = max(1, total)
    let sum = max(1, sizes.reduce(Int64(0)) { $0 + Int64(max(1, $1)) })
    var ranges: [(Int32, Int32)] = []
    var cursor: Int64 = 0
    for index in 0..<count {
        let next: Int64
        if index + 1 == count {
            next = Int64(total)
        } else {
            let weight = Int64(max(1, sizes[index]))
            next = cursor + Int64(total) * weight / sum
        }
        let start = Int32(min(max(0, cursor), Int64(total - 1)))
        let end = Int32(min(max(Int64(start) + 1, next), Int64(total)))
        ranges.append((start, end - start))
        cursor = next
    }
    return ranges
}


public final class MacOSInputInjector {
    private var currentMousePosition: CGPoint
    private var protocolPosition: CGPoint
    private(set) var currentModifierFlags = CGEventFlags()
    private let layout: MacOSDisplayLayout

    public init(layout: MacOSDisplayLayout? = nil) {
        let resolved = layout ?? .current()
        self.layout = resolved
        let physical = CGEvent(source: nil)?.location ?? .zero
        self.currentMousePosition = physical
        self.protocolPosition = CGPoint(x: physical.x - CGFloat(resolved.originX), y: physical.y - CGFloat(resolved.originY))
    }

    public func postMouseMove(x: UInt16, y: UInt16) {
        protocolPosition = CGPoint(x: CGFloat(x), y: CGFloat(y))
        let point = layout.physicalPoint(x: x, y: y)
        currentMousePosition = point
        guard let event = CGEvent(mouseEventSource: nil, mouseType: .mouseMoved, mouseCursorPosition: point, mouseButton: .left) else { return }
        event.flags = currentModifierFlags
        event.post(tap: .cghidEventTap)
    }

    public func postMouseRelative(dx: Int16, dy: Int16) {
        let newX = protocolPosition.x + CGFloat(dx)
        let newY = protocolPosition.y + CGFloat(dy)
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
