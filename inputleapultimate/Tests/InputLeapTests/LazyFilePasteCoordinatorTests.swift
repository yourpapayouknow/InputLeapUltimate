import Foundation
import AppKit
import Testing
@testable import InputLeapApp
@testable import InputLeapCore
@testable import InputLeapPlatform
@testable import InputLeapProtocol

struct LazyFilePasteCoordinatorTests {
    private final class ResolverBox: @unchecked Sendable {
        let resolver: () -> URL?
        var result: URL?

        init(resolver: @escaping () -> URL?) {
            self.resolver = resolver
        }
    }

    private final class RequestBox: @unchecked Sendable {
        private let lock = NSLock()
        private var value: FileClipboardRequest?

        func set(_ request: FileClipboardRequest) {
            lock.withLock { value = request }
        }

        func get() -> FileClipboardRequest? {
            lock.withLock { value }
        }
    }

    @Test func testResolutionRequestsThenWaitsForMatchingTransfer() throws {
        let coordinator = LazyFilePasteCoordinator()
        let offerID = UUID()
        let itemID = UUID()
        let offer = try FileClipboardOffer(
            id: offerID,
            items: [
                try FileClipboardItem(
                    id: itemID,
                    name: "source.txt",
                    kind: .file,
                    size: 12
                ),
            ]
        )
        let requestBox = RequestBox()
        let requestSent = DispatchSemaphore(value: 0)
        let resolvers = coordinator.install(offer: offer) {
            requestBox.set($0)
            requestSent.signal()
        }

        #expect(requestSent.wait(timeout: .now() + 0.02) == .timedOut)
        let resolverBox = ResolverBox(resolver: try #require(resolvers.first?.resolve))
        let resolutionFinished = DispatchSemaphore(value: 0)
        DispatchQueue.global().async {
            resolverBox.result = resolverBox.resolver()
            resolutionFinished.signal()
        }

        #expect(requestSent.wait(timeout: .now() + 1) == .success)
        #expect(requestBox.get()?.offerID == offerID)
        #expect(requestBox.get()?.itemIDs == [itemID])
        #expect(resolutionFinished.wait(timeout: .now() + 0.02) == .timedOut)

        let receivedURL = URL(fileURLWithPath: "/tmp/received.txt")
        coordinator.complete(transferID: itemID, url: receivedURL)
        #expect(resolutionFinished.wait(timeout: .now() + 1) == .success)
        #expect(resolverBox.result == receivedURL)
    }

    @Test func testClipboardReplacementPreservesRequestedResolution() throws {
        let coordinator = LazyFilePasteCoordinator()
        let oldItemID = UUID()
        let oldOffer = try FileClipboardOffer(
            id: UUID(),
            items: [
                try FileClipboardItem(
                    id: oldItemID,
                    name: "requested.txt",
                    kind: .file,
                    size: 1
                ),
            ]
        )
        let requestSent = DispatchSemaphore(value: 0)
        let oldFiles = coordinator.install(offer: oldOffer) { _ in
            requestSent.signal()
        }
        let resolverBox = ResolverBox(
            resolver: try #require(oldFiles.first?.resolve)
        )
        let resolutionFinished = DispatchSemaphore(value: 0)
        DispatchQueue.global().async {
            resolverBox.result = resolverBox.resolver()
            resolutionFinished.signal()
        }
        #expect(requestSent.wait(timeout: .now() + 1) == .success)

        coordinator.retireUnrequested()
        let replacementOffer = try FileClipboardOffer(
            id: UUID(),
            items: [
                try FileClipboardItem(
                    id: UUID(),
                    name: "replacement.txt",
                    kind: .file,
                    size: 1
                ),
            ]
        )
        _ = coordinator.install(offer: replacementOffer) { _ in }

        oldFiles[0].didFinish()
        let receivedURL = URL(fileURLWithPath: "/tmp/requested.txt")
        coordinator.complete(transferID: oldItemID, url: receivedURL)
        #expect(resolutionFinished.wait(timeout: .now() + 1) == .success)
        #expect(resolverBox.result == receivedURL)
        #expect(coordinator.item(for: oldItemID) == nil)
    }

    @Test func testCancellationUnblocksPendingResolution() throws {
        let coordinator = LazyFilePasteCoordinator()
        let itemID = UUID()
        let offer = try FileClipboardOffer(
            id: UUID(),
            items: [
                try FileClipboardItem(
                    id: itemID,
                    name: "cancelled.txt",
                    kind: .file,
                    size: 1
                ),
            ]
        )
        let requestSent = DispatchSemaphore(value: 0)
        let resolvers = coordinator.install(offer: offer) { _ in
            requestSent.signal()
        }
        let resolverBox = ResolverBox(resolver: try #require(resolvers.first?.resolve))
        let resolutionFinished = DispatchSemaphore(value: 0)
        DispatchQueue.global().async {
            resolverBox.result = resolverBox.resolver()
            resolutionFinished.signal()
        }

        #expect(requestSent.wait(timeout: .now() + 1) == .success)
        coordinator.cancel(
            try FileClipboardRequest(offerID: offer.id, itemIDs: [itemID])
        )
        #expect(resolutionFinished.wait(timeout: .now() + 1) == .success)
        #expect(resolverBox.result == nil)
    }

    @Test @MainActor func testMainThreadResolutionKeepsRunLoopResponsive() throws {
        let coordinator = LazyFilePasteCoordinator()
        let itemID = UUID()
        let offer = try FileClipboardOffer(
            id: UUID(),
            items: [
                try FileClipboardItem(
                    id: itemID,
                    name: "responsive.txt",
                    kind: .file,
                    size: 1
                ),
            ]
        )
        let resolver = try #require(
            coordinator.install(offer: offer) { _ in }.first?.resolve
        )
        let receivedURL = URL(fileURLWithPath: "/tmp/responsive.txt")
        DispatchQueue.global().asyncAfter(deadline: .now() + 0.05) {
            coordinator.complete(transferID: itemID, url: receivedURL)
        }

        let mainRunLoopHandledSource = DispatchSemaphore(value: 0)
        _ = Timer.scheduledTimer(withTimeInterval: 0.001, repeats: false) { _ in
            mainRunLoopHandledSource.signal()
            coordinator.complete(transferID: itemID, url: receivedURL)
        }

        #expect(resolver() == receivedURL)
        #expect(mainRunLoopHandledSource.wait(timeout: .now()) == .success)
    }

    @Test @MainActor func testPasteboardResolutionTriggersRealQUICTransfer() async throws {
        let pemURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL/InputLeap.pem")
        guard FileManager.default.fileExists(atPath: pemURL.path) else { return }

        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let received = root.appendingPathComponent("received")
        let source = root.appendingPathComponent("delayed.txt")
        try FileManager.default.createDirectory(at: received, withIntermediateDirectories: true)
        try Data("before paste".utf8).write(to: source)
        defer { try? FileManager.default.removeItem(at: root) }

        let identity = try ControlTLSIdentity(pemURL: pemURL)
        let coordinator = LazyFilePasteCoordinator()
        let receiver = try QUICFileTransferReceiver(
            destinationDirectory: received,
            identity: identity,
            trustedPeerCertificateSHA256: [identity.certificateSHA256],
            onFileReceived: {
                coordinator.complete(transferID: $0, url: $1)
            }
        )
        try receiver.start(port: 24_909)
        defer { receiver.stop() }
        try await Task.sleep(for: .milliseconds(100))

        let sender = try QUICFileTransferSender(
            identity: identity,
            trustedPeerCertificateSHA256: [identity.certificateSHA256]
        )
        let itemID = UUID()
        let offer = try FileClipboardOffer(
            id: UUID(),
            items: [
                try FileClipboardItem(
                    id: itemID,
                    name: source.lastPathComponent,
                    kind: .file,
                    size: UInt64(try Data(contentsOf: source).count)
                ),
            ]
        )
        let resolvers = coordinator.install(offer: offer) { request in
            guard request.itemIDs == [itemID] else { return }
            Task.detached {
                try await sender.sendFile(
                    at: source,
                    host: "127.0.0.1",
                    port: 24_909,
                    transferID: itemID
                )
            }
        }

        let pasteboard = NSPasteboard(
            name: NSPasteboard.Name("InputLeapTests.\(UUID().uuidString)")
        )
        pasteboard.clearContents()
        defer { pasteboard.releaseGlobally() }
        let manager = MacOSPasteboardManager(pasteboard: pasteboard)
        #expect(manager.setLazyFileURLs(resolvers))
        let destination = quicTransferDestinationDirectory(
            base: received,
            transferID: itemID
        ).appendingPathComponent(source.lastPathComponent)
        #expect(!FileManager.default.fileExists(atPath: destination.path))

        try Data("content read only after paste".utf8).write(to: source)
        let item = try #require(pasteboard.pasteboardItems?.first)
        #expect(item.string(forType: .fileURL) == destination.absoluteString)
        #expect(try Data(contentsOf: destination) == Data(contentsOf: source))
    }

    @Test @MainActor func testFolderZIPIsCreatedOnlyAfterPasteThenExtracted() async throws {
        let pemURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/InputLeap/SSL/InputLeap.pem")
        guard FileManager.default.fileExists(atPath: pemURL.path) else { return }

        let root = FileManager.default.temporaryDirectory
            .appendingPathComponent(UUID().uuidString, isDirectory: true)
        let source = root.appendingPathComponent("Project", isDirectory: true)
        let nested = source.appendingPathComponent("Sources", isDirectory: true)
        let archive = root.appendingPathComponent("outgoing/Project.zip")
        let received = root.appendingPathComponent("received", isDirectory: true)
        let incomingCache = root.appendingPathComponent("incoming-cache", isDirectory: true)
        try FileManager.default.createDirectory(at: nested, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: received, withIntermediateDirectories: true)
        try Data("created after paste".utf8).write(
            to: nested.appendingPathComponent("main.txt")
        )
        defer { try? FileManager.default.removeItem(at: root) }

        let identity = try ControlTLSIdentity(pemURL: pemURL)
        let coordinator = LazyFilePasteCoordinator()
        let receiver = try QUICFileTransferReceiver(
            destinationDirectory: received,
            delayedCacheDirectory: incomingCache,
            identity: identity,
            trustedPeerCertificateSHA256: [identity.certificateSHA256],
            onFileReceived: { transferID, archiveURL in
                guard let transferID,
                      let item = coordinator.item(for: transferID) else {
                    return
                }
                Task.detached {
                    do {
                        let extracted = try await MacOSFolderArchive.extractZIP(
                            at: archiveURL,
                            into: archiveURL.deletingLastPathComponent()
                                .appendingPathComponent("expanded", isDirectory: true),
                            expectedDirectoryName: item.name
                        )
                        coordinator.complete(transferID: transferID, url: extracted)
                    } catch {
                        coordinator.fail(transferID: transferID)
                    }
                }
            }
        )
        try receiver.start(port: 24_910)
        defer { receiver.stop() }
        try await Task.sleep(for: .milliseconds(100))

        let sender = try QUICFileTransferSender(
            identity: identity,
            trustedPeerCertificateSHA256: [identity.certificateSHA256]
        )
        let itemID = UUID()
        let offer = try FileClipboardOffer(
            id: UUID(),
            items: [
                try FileClipboardItem(
                    id: itemID,
                    name: source.lastPathComponent,
                    kind: .directory,
                    size: 0,
                    archiveFormat: .zip
                ),
            ]
        )
        let resolvers = coordinator.install(offer: offer) { request in
            guard request.itemIDs == [itemID] else { return }
            Task.detached {
                do {
                    try await MacOSFolderArchive.createZIP(from: source, at: archive)
                    try await sender.sendFile(
                        at: archive,
                        host: "127.0.0.1",
                        port: 24_910,
                        transferID: itemID
                    )
                } catch {
                    coordinator.fail(transferID: itemID)
                }
            }
        }

        let pasteboard = NSPasteboard(
            name: NSPasteboard.Name("InputLeapTests.\(UUID().uuidString)")
        )
        pasteboard.clearContents()
        defer { pasteboard.releaseGlobally() }
        let manager = MacOSPasteboardManager(pasteboard: pasteboard)
        #expect(manager.setLazyFileURLs(resolvers))
        #expect(!FileManager.default.fileExists(atPath: archive.path))

        let expectedFolder = quicTransferDestinationDirectory(
            base: received,
            transferID: itemID,
            delayedCacheDirectory: incomingCache
        )
        .appendingPathComponent("expanded/Project", isDirectory: true)
        let item = try #require(pasteboard.pasteboardItems?.first)
        #expect(item.string(forType: .fileURL) == expectedFolder.absoluteString)
        #expect(FileManager.default.fileExists(atPath: archive.path))
        #expect(
            try Data(contentsOf: expectedFolder.appendingPathComponent("Sources/main.txt"))
                == Data("created after paste".utf8)
        )
    }
}
