import Foundation
import InputLeapProtocol

final class LazyFilePasteCoordinator: @unchecked Sendable {
    private struct Entry {
        let offerID: UUID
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
                ($0.id, Entry(offerID: offer.id, sendRequest: sendRequest))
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
        let deadline = Date(timeIntervalSinceNow: 35)
        while let current = entries[itemID], current.receivedURL == nil {
            guard condition.wait(until: deadline) else {
                if var current = entries[itemID], current.receivedURL == nil {
                    current.requested = false
                    entries[itemID] = current
                }
                condition.unlock()
                return nil
            }
        }
        let url = entries[itemID]?.receivedURL
        condition.unlock()
        return url
    }
}
