import Foundation
import InputLeapProtocol
import InputLeapPlatform

final class LazyFilePasteCoordinator: @unchecked Sendable {
    private struct Entry {
        let offerID: UUID
        let item: FileClipboardItem
        let sendRequest: @Sendable (FileClipboardRequest) -> Void
        var requested = false
        var receivedURL: URL?
        var providerFinished = false
    }

    private let condition = NSCondition()
    private var entries: [UUID: Entry] = [:]

    func install(
        offer: FileClipboardOffer,
        sendRequest: @escaping @Sendable (FileClipboardRequest) -> Void
    ) -> [MacOSLazyFile] {
        condition.lock()
        entries = entries.filter { $0.value.requested }
        for item in offer.items where entries[item.id] == nil {
            entries[item.id] = Entry(
                offerID: offer.id,
                item: item,
                sendRequest: sendRequest
            )
        }
        condition.broadcast()
        condition.unlock()

        return offer.items.map { item in
            MacOSLazyFile(
                resolve: { [weak self] in
                    self?.resolve(offerID: offer.id, itemID: item.id)
                },
                didFinish: { [weak self] in
                    self?.finish(offerID: offer.id, itemID: item.id)
                }
            )
        }
    }

    func retireUnrequested() {
        condition.lock()
        entries = entries.filter { $0.value.requested }
        condition.broadcast()
        condition.unlock()
    }

    private func finish(offerID: UUID, itemID: UUID) {
        condition.lock()
        if var entry = entries[itemID], entry.offerID == offerID {
            if entry.requested, entry.receivedURL == nil {
                entry.providerFinished = true
                entries[itemID] = entry
            } else {
                entries.removeValue(forKey: itemID)
            }
        }
        condition.broadcast()
        condition.unlock()
    }

    func complete(transferID: UUID?, url: URL) {
        guard let transferID else { return }
        condition.lock()
        if var entry = entries[transferID] {
            entry.receivedURL = url
            entries[transferID] = entry
            condition.broadcast()
        }
        condition.unlock()
    }

    func item(for transferID: UUID) -> FileClipboardItem? {
        condition.lock()
        let item = entries[transferID]?.item
        condition.unlock()
        return item
    }

    func fail(transferID: UUID) {
        condition.lock()
        entries.removeValue(forKey: transferID)
        condition.broadcast()
        condition.unlock()
    }

    func cancel(_ request: FileClipboardRequest) {
        condition.lock()
        for itemID in request.itemIDs
        where entries[itemID]?.offerID == request.offerID {
            entries.removeValue(forKey: itemID)
        }
        condition.broadcast()
        condition.unlock()
    }

    func cancelAll() {
        condition.lock()
        entries.removeAll()
        condition.broadcast()
        condition.unlock()
    }

    private func resolve(offerID: UUID, itemID: UUID) -> URL? {
        condition.lock()
        guard var entry = entries[itemID], entry.offerID == offerID else {
            condition.unlock()
            return nil
        }

        let shouldRequest = !entry.requested
        entry.requested = true
        entries[itemID] = entry
        condition.unlock()

        if shouldRequest,
           let request = try? FileClipboardRequest(
               offerID: entry.offerID,
               itemIDs: [itemID]
           ) {
            entry.sendRequest(request)
        }

        condition.lock()
        while let current = entries[itemID], current.receivedURL == nil {
            if Thread.isMainThread {
                condition.unlock()
                RunLoop.current.run(until: Date(timeIntervalSinceNow: 0.01))
                condition.lock()
            } else {
                condition.wait()
            }
        }
        let url = entries[itemID]?.receivedURL
        if entries[itemID]?.providerFinished == true {
            entries.removeValue(forKey: itemID)
        }
        condition.unlock()
        return url
    }
}
