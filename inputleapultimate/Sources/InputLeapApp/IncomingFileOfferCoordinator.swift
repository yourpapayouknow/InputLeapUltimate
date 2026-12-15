import Foundation
import InputLeapProtocol

/// 接收远端文件 offer 的状态机：后台拉取全部条目，就绪后一次性发布真实文件 URL。
/// 失败、取消、超时或被更新的剪贴板取代时只放弃本次 offer，不触碰剪贴板。
@MainActor
final class IncomingFileOfferCoordinator {
    enum Action: Equatable {
        case request(FileClipboardRequest)
        case cancel(FileClipboardRequest)
        case publish([URL])
        case drop(String)
    }

    private struct State {
        let offer: FileClipboardOffer
        let startedAt: Date
        var pending: [UUID]
        var ready: [UUID: URL]
    }

    private var state: State?

    var hasActiveOffer: Bool { state != nil }

    func item(for transferID: UUID) -> FileClipboardItem? {
        state?.offer.items.first { $0.id == transferID }
    }

    @discardableResult
    func start(offer: FileClipboardOffer, now: Date = Date()) -> [Action] {
        var actions: [Action] = []
        if let existing = state, !existing.pending.isEmpty,
           let cancel = try? FileClipboardRequest(
               offerID: existing.offer.id,
               itemIDs: existing.pending
           ) {
            actions.append(.cancel(cancel))
        }
        let pending = offer.items.map(\.id)
        state = State(offer: offer, startedAt: now, pending: pending, ready: [:])
        if let request = try? FileClipboardRequest(offerID: offer.id, itemIDs: pending) {
            actions.append(.request(request))
        } else {
            state = nil
            actions.append(.drop("invalid file request"))
        }
        return actions
    }

    @discardableResult
    func complete(itemID: UUID, url: URL) -> [Action] {
        guard var current = state, current.pending.contains(itemID) else { return [] }
        current.pending.removeAll { $0 == itemID }
        current.ready[itemID] = url
        state = current
        return publishIfSettled()
    }

    @discardableResult
    func fail(itemID: UUID, reason: String) -> [Action] {
        guard var current = state, current.pending.contains(itemID) else { return [] }
        current.pending.removeAll { $0 == itemID }
        state = current
        return publishIfSettled(dropReason: reason)
    }

    @discardableResult
    func cancel(offerID: UUID, itemIDs: [UUID]) -> [Action] {
        guard var current = state, current.offer.id == offerID else { return [] }
        current.pending.removeAll { itemIDs.contains($0) }
        state = current
        return publishIfSettled(dropReason: "cancelled by peer")
    }

    @discardableResult
    func expire(now: Date = Date(), timeout: TimeInterval = 90) -> [Action] {
        guard let current = state,
              now.timeIntervalSince(current.startedAt) >= timeout else { return [] }
        state = nil
        var actions: [Action] = []
        if let cancel = cancelRequest(for: current) {
            actions.append(.cancel(cancel))
        }
        actions.append(.drop("timed out"))
        return actions
    }

    @discardableResult
    func cancelAll(reason: String) -> [Action] {
        guard let current = state else { return [] }
        state = nil
        var actions: [Action] = []
        if let cancel = cancelRequest(for: current) {
            actions.append(.cancel(cancel))
        }
        actions.append(.drop(reason))
        return actions
    }

    private func publishIfSettled(dropReason: String = "no usable files") -> [Action] {
        guard let current = state, current.pending.isEmpty else { return [] }
        state = nil
        let urls = current.offer.items.compactMap { current.ready[$0.id] }
        guard !urls.isEmpty else { return [.drop(dropReason)] }
        return [.publish(urls)]
    }

    private func cancelRequest(for current: State) -> FileClipboardRequest? {
        guard !current.pending.isEmpty else { return nil }
        return try? FileClipboardRequest(offerID: current.offer.id, itemIDs: current.pending)
    }
}
