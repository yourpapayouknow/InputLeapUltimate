import Testing
import Foundation
import AppKit
import CoreGraphics
@testable import InputLeapPlatform

struct PlatformTests {
    @Test func testKeyMapping() {
        #expect(MacOSKeyMap.keyIDToCGKeyCode(0x0061) == 0x00) // 'a' -> 0x00
        #expect(MacOSKeyMap.keyIDToCGKeyCode(0xEF0D) == 0x24) // Return -> 0x24
        #expect(MacOSKeyMap.keyIDToCGKeyCode(0xEF1B) == 0x35) // Escape -> 0x35
    }

    @Test func testFunctionAndPunctuationKeyMapping() {
        let functionKeys: [UInt16: CGKeyCode] = [
            0xefbe: 0x7a, 0xefbf: 0x78, 0xefc0: 0x63, 0xefc1: 0x76,
            0xefc2: 0x60, 0xefc3: 0x61, 0xefc4: 0x62, 0xefc5: 0x64,
            0xefc6: 0x65, 0xefc7: 0x6d, 0xefc8: 0x67, 0xefc9: 0x6f,
        ]
        let punctuation: [UInt16: CGKeyCode] = [
            0x003d: 0x18, 0x002b: 0x18,
            0x002d: 0x1b, 0x005f: 0x1b,
            0x005d: 0x1e, 0x007d: 0x1e,
            0x005b: 0x21, 0x007b: 0x21,
            0x0027: 0x27, 0x0022: 0x27,
            0x003b: 0x29, 0x003a: 0x29,
            0x005c: 0x2a, 0x007c: 0x2a,
            0x002c: 0x2b, 0x003c: 0x2b,
            0x002f: 0x2c, 0x003f: 0x2c,
            0x002e: 0x2f, 0x003e: 0x2f,
            0x0060: 0x32, 0x007e: 0x32,
        ]

        for (keyID, keyCode) in functionKeys.merging(punctuation, uniquingKeysWith: { first, _ in first }) {
            #expect(MacOSKeyMap.keyIDToCGKeyCode(keyID) == keyCode)
        }
    }

    @Test func testNavigationKeyMappingInBothDirections() {
        let navigationKeys: [UInt16: CGKeyCode] = [
            0xef9f: 0x75,
            0xef50: 0x73,
            0xef57: 0x77,
            0xef55: 0x74,
            0xef56: 0x79,
        ]

        for (keyID, keyCode) in navigationKeys {
            #expect(MacOSKeyMap.keyIDToCGKeyCode(keyID) == keyCode)
            #expect(MacOSKeyMap.cgKeyCodeToKeyID(keyCode) == keyID)
        }
    }

    @Test func testCapturedKeyAndModifierMapping() {
        #expect(MacOSKeyMap.cgKeyCodeToKeyID(0x00) == 0x0061)
        #expect(MacOSKeyMap.cgKeyCodeToKeyID(0x29) == 0x003b)
        #expect(MacOSKeyMap.cgKeyCodeToKeyID(0x7a) == 0xefbe)

        let mask: UInt16 = 0x001f
        #expect(MacOSKeyMap.cgEventFlagsToMask(MacOSKeyMap.maskToCGEventFlags(mask)) == mask)
    }

    /* 不同高度横向并排：每列独立拉伸到逻辑全高，协议底边始终映射到对应屏底边。 */
    @Test func testDisplayLayoutMapsMixedHeightScreensWithoutDeadZone() {
        let layout = MacOSDisplayLayout.build(
            originX: -2732,
            originY: -235,
            width: 6172,
            height: 2048,
            rects: [
                (-2732, -235, 2732, 2048),
                (0, 0, 3440, 1440),
            ]
        )
        #expect(layout.physicalPoint(x: 0, y: 2047) == CGPoint(x: -2732, y: 1812))
        #expect(layout.physicalPoint(x: 6171, y: 2047) == CGPoint(x: 3439, y: 1439))
        #expect(layout.physicalPoint(x: 2732, y: 2047) == CGPoint(x: 0, y: 1439))
        #expect(layout.physicalPoint(x: 6171, y: 0) == CGPoint(x: 3439, y: 0))
    }

    @Test func testDisplayLayoutSingleScreenIsIdentity() {
        let bounds = MacOSDisplayBounds(x: -1280, y: 0, width: 3840, height: 2160)
        let layout = MacOSDisplayLayout.single(bounds)
        #expect(layout.physicalPoint(x: 0, y: 0) == CGPoint(x: -1280, y: 0))
        #expect(layout.physicalPoint(x: 3839, y: 2159) == CGPoint(x: 2559, y: 2159))
    }

    @Test func testMouseModifierStateTracksKeyMasks() {
        let injector = MacOSInputInjector()

        injector.setModifierMask(0x001a)
        #expect(injector.currentModifierFlags == [.maskShift, .maskAlternate, .maskCommand])

        injector.setModifierMask(0)
        #expect(injector.currentModifierFlags.isEmpty)
    }

    @Test func testRelativeMouseCoordinatesStayInProtocolRange() {
        #expect(inputLeapCoordinate(-1) == 0)
        #expect(inputLeapCoordinate(123) == 123)
        #expect(inputLeapCoordinate(70_000) == UInt16.max)
    }

    @Test func testScrollWheelPreservesPreciseInputLeapDeltas() {
        #expect(inputLeapScrollWheelDelta(1, scrollSpeed: 0) == 120)
        #expect(inputLeapScrollWheelDelta(-0.5, scrollSpeed: 0) == -60)
        #expect(inputLeapScrollWheelDelta(1, scrollSpeed: 0.5) == 56)

        let axes = macOSInjectedScrollWheelAxes(xDelta: 30, yDelta: -60)
        #expect(axes.horizontal == -30)
        #expect(axes.vertical == -60)
    }

    @Test func testCursorWarpTrackingMatchesOriginalMacOSMotion() {
        let center = CGPoint(x: 960, y: 540)
        let movement = inputLeapCursorDelta(from: center, to: CGPoint(x: 972, y: 533))
        #expect(movement.x == 12)
        #expect(movement.y == -7)

        let warpFeedback = inputLeapCursorDelta(from: center, to: center)
        #expect(warpFeedback.x == 0)
        #expect(warpFeedback.y == 0)
    }

    @Test func testPrimaryCaptureUsesOriginalHIDEventTap() {
        #expect(MacOSInputCapture.eventTapLocation.rawValue == CGEventTapLocation.cghidEventTap.rawValue)
    }

    // 验证本机界面事件不会同步等待服务器队列。
    @Test func testLocalCaptureDeliveryDoesNotBlockButtons() {
        let bounds = MacOSDisplayBounds(x: 0, y: 0, width: 1920, height: 1080)

        #expect(inputLeapCaptureDelivery(
            for: .mouseMovedOnPrimary(x: 100, y: 100, bounds: bounds, modifierMask: 0),
            isOnScreen: true
        ) == .asynchronous)
        #expect(inputLeapCaptureDelivery(
            for: .mouseDown(button: 1, modifierMask: 0),
            isOnScreen: true
        ) == .passThrough)
        #expect(inputLeapCaptureDelivery(
            for: .mouseDown(button: 1, modifierMask: 0),
            isOnScreen: false
        ) == .synchronous)
    }

    @Test @MainActor func testFilePasteboardDetectionAndPublish() throws {
        let pasteboard = NSPasteboard(
            name: NSPasteboard.Name("InputLeapTests.\(UUID().uuidString)")
        )
        pasteboard.clearContents()
        defer { pasteboard.releaseGlobally() }

        let sourceURL = URL(fileURLWithPath: "/tmp/source.txt")
        let copiedItem = NSPasteboardItem()
        copiedItem.setString("source.txt", forType: .string)
        copiedItem.setString(sourceURL.absoluteString, forType: .fileURL)
        #expect(pasteboard.writeObjects([copiedItem]))
        let manager = MacOSPasteboardManager(pasteboard: pasteboard)
        let copiedSnapshot = manager.readSnapshot()
        #expect(copiedSnapshot.text == "source.txt")
        #expect(copiedSnapshot.fileURLs == [sourceURL])

        let receivedURL = URL(fileURLWithPath: "/tmp/received.txt")
        #expect(manager.setFileURLs([receivedURL]))
        let snapshot = manager.readSnapshot()
        #expect(snapshot.fileURLs == [receivedURL])
        #expect(snapshot.fileURLs.first?.lastPathComponent == "received.txt")
        #expect(!manager.hasChanged())

        manager.setText("replacement")
        #expect(manager.readSnapshot().text == "replacement")
    }

    // 验证纯图像剪贴板完成回环。
    @Test @MainActor func testImagePasteboardRoundTrip() throws {
        let pasteboard = NSPasteboard(
            name: NSPasteboard.Name("InputLeapTests.\(UUID().uuidString)")
        )
        pasteboard.clearContents()
        defer { pasteboard.releaseGlobally() }

        let representation = try #require(NSBitmapImageRep(
            bitmapDataPlanes: nil,
            pixelsWide: 1,
            pixelsHigh: 1,
            bitsPerSample: 8,
            samplesPerPixel: 4,
            hasAlpha: true,
            isPlanar: false,
            colorSpaceName: .deviceRGB,
            bytesPerRow: 4,
            bitsPerPixel: 32
        ))
        let pixels = try #require(representation.bitmapData)
        pixels[0] = 255
        pixels[1] = 0
        pixels[2] = 0
        pixels[3] = 255
        let tiff = try #require(representation.representation(using: .tiff, properties: [:]))
        let copiedItem = NSPasteboardItem()
        copiedItem.setData(tiff, forType: .tiff)
        #expect(pasteboard.writeObjects([copiedItem]))

        let manager = MacOSPasteboardManager(pasteboard: pasteboard)
        let snapshot = manager.readSnapshot()
        #expect(snapshot.fileURLs.isEmpty)
        guard case .png(let png) = snapshot.image else {
            Issue.record("TIFF image was not converted to PNG")
            return
        }
        #expect(png.starts(with: [137, 80, 78, 71, 13, 10, 26, 10]))
        #expect(manager.setImage(.png(png)))
        #expect(pasteboard.data(forType: .png) == png)
    }

    // 验证混合剪贴板优先识别文件。
    @Test @MainActor func testMixedPasteboardPrefersFiles() throws {
        let pasteboard = NSPasteboard(
            name: NSPasteboard.Name("InputLeapTests.\(UUID().uuidString)")
        )
        pasteboard.clearContents()
        defer { pasteboard.releaseGlobally() }

        let sourceURL = URL(fileURLWithPath: "/tmp/wechat-image.jpg")
        let copiedItem = NSPasteboardItem()
        copiedItem.setString(sourceURL.absoluteString, forType: .fileURL)
        copiedItem.setData(Data([137, 80, 78, 71]), forType: .tiff)
        #expect(pasteboard.writeObjects([copiedItem]))

        let manager = MacOSPasteboardManager(pasteboard: pasteboard)
        let snapshot = manager.readSnapshot()
        #expect(snapshot.fileURLs == [sourceURL])
        #expect(snapshot.image == nil)
    }

    @Test func testNativeFolderZIPRoundTripAndTraversalValidation() async throws {
        let root = FileManager.default.temporaryDirectory
            .appendingPathComponent(UUID().uuidString, isDirectory: true)
        let source = root.appendingPathComponent("Project", isDirectory: true)
        let nested = source.appendingPathComponent("Sources", isDirectory: true)
        let assets = source.appendingPathComponent("Assets", isDirectory: true)
        let archive = root.appendingPathComponent("outgoing/Project.zip")
        let extracted = root.appendingPathComponent("extracted", isDirectory: true)
        try FileManager.default.createDirectory(at: nested, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: assets, withIntermediateDirectories: true)
        try Data("folder payload".utf8).write(
            to: nested.appendingPathComponent("main.txt")
        )
        try Data("linked payload".utf8).write(
            to: assets.appendingPathComponent("original.txt")
        )
        try FileManager.default.createSymbolicLink(
            atPath: nested.appendingPathComponent("internal-link.txt").path,
            withDestinationPath: "../Assets/original.txt"
        )
        defer { try? FileManager.default.removeItem(at: root) }

        #expect(!FileManager.default.fileExists(atPath: archive.path))
        try await MacOSFolderArchive.createZIP(from: source, at: archive)
        #expect(FileManager.default.fileExists(atPath: archive.path))

        let extractedFolder = try await MacOSFolderArchive.extractZIP(
            at: archive,
            into: extracted,
            expectedDirectoryName: source.lastPathComponent
        )
        #expect(
            try Data(contentsOf: extractedFolder.appendingPathComponent("Sources/main.txt"))
                == Data("folder payload".utf8)
        )
        let extractedLink = extractedFolder.appendingPathComponent("Sources/internal-link.txt")
        #expect(try Data(contentsOf: extractedLink) == Data("linked payload".utf8))
        #expect(
            try extractedLink.resourceValues(forKeys: [.isSymbolicLinkKey])
                .isSymbolicLink != true
        )
        #expect(throws: MacOSFolderArchiveError.invalidArchive) {
            try MacOSFolderArchive.validateZIPEntries(
                "Project/file.txt\n../escape.txt\n",
                expectedDirectoryName: "Project"
            )
        }
        try MacOSFolderArchive.validateZIPEntries(
            "zipinfo-garbled-root/file.txt\n",
            expectedDirectoryName: "量化交易绕不开的开源库"
        )
        #expect(throws: MacOSFolderArchiveError.invalidArchive) {
            try MacOSFolderArchive.validateZIPEntries(
                "Project/file.txt\nOther/file.txt\n",
                expectedDirectoryName: "Project"
            )
        }
        #expect(throws: MacOSFolderArchiveError.invalidArchive) {
            try MacOSFolderArchive.validateZIPEntryAttributes(
                "lrwxr-xr-x  3.0 unx 4 bx stor 24-Jul-24 01:00 Project/link"
            )
        }
        let outsideFile = root.appendingPathComponent("outside.txt")
        try Data("outside payload".utf8).write(to: outsideFile)
        try FileManager.default.createSymbolicLink(
            at: source.appendingPathComponent("unsafe-link"),
            withDestinationURL: outsideFile
        )
        do {
            try await MacOSFolderArchive.createZIP(
                from: source,
                at: root.appendingPathComponent("outgoing/unsafe.zip")
            )
            Issue.record("Directory containing a symbolic link was archived")
        } catch MacOSFolderArchiveError.invalidSourceDirectory {
            // Expected.
        }
    }

    @Test func testFolderArchiveCommandCancellationTerminatesProcess() async throws {
        let command = Task {
            try await MacOSFolderArchive.run("/bin/sleep", arguments: ["10"])
        }
        try await Task.sleep(for: .milliseconds(50))
        let start = ContinuousClock.now
        command.cancel()

        do {
            _ = try await command.value
            Issue.record("Cancelled archive command completed without CancellationError")
        } catch is CancellationError {
            #expect(start.duration(to: .now) < .seconds(1))
        }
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
