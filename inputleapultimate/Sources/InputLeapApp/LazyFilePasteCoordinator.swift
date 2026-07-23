import Foundation
import InputLeapProtocol

final class LazyFilePasteCoordinator: @unchecked Sendable {
    private struct Entry {
        let offerID: UUID
        let item: FileClipboardItem
        let sendRequest: @Sendable (FileClipboardRequest) -> Void
        var requested = false
        var receivedURL: URL?
    }

    private let condition = NSCondition()
    private var entries: [UUID: Entry] = [:]

    func install(
        offer: FileClipboardOffer,
        sendRequest: @escaping @Sendable (FileClipboardRequest) -> Void
    ) -> [() -> URL?] {
        condition.lock()
        entries = Dictionary(
            uniqueKeysWithValues: offer.items.map {
                (
                    $0.id,
                    Entry(offerID: offer.id, item: $0, sendRequest: sendRequest)
                )
            }
        )
        condition.broadcast()
        condition.unlock()

        return offer.items.map { item in
            { [weak self] in self?.resolve(itemID: item.id) }
        }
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

    private func resolve(itemID: UUID) -> URL? {
        condition.lock()
        guard var entry = entries[itemID] else {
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
            condition.wait()
        }
        let url = entries[itemID]?.receivedURL
        condition.unlock()
        return url
    }
}
