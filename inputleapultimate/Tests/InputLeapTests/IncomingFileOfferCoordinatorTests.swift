import Foundation
import Testing
@testable import InputLeapApp
@testable import InputLeapProtocol

struct IncomingFileOfferCoordinatorTests {
    private func makeOffer(ids: [UUID], names: [String]) throws -> FileClipboardOffer {
        try FileClipboardOffer(
            id: UUID(),
            items: zip(ids, names).map { id, name in
                try FileClipboardItem(id: id, name: name, kind: .file, size: 1)
            }
        )
    }

    @Test @MainActor func testOfferRequestsAllItemsAndPublishesWhenAllReady() throws {
        let coordinator = IncomingFileOfferCoordinator()
        let firstID = UUID()
        let secondID = UUID()
        let offer = try makeOffer(ids: [firstID, secondID], names: ["a.txt", "b.txt"])

        let startActions = coordinator.start(offer: offer)
        #expect(startActions.count == 1)
        guard case .request(let request) = startActions.first else {
            Issue.record("expected request action")
            return
        }
        #expect(request.offerID == offer.id)
        #expect(request.itemIDs == [firstID, secondID])

        let firstURL = URL(fileURLWithPath: "/tmp/a.txt")
        let secondURL = URL(fileURLWithPath: "/tmp/b.txt")
        #expect(coordinator.complete(itemID: secondID, url: secondURL).isEmpty)
        let actions = coordinator.complete(itemID: firstID, url: firstURL)
        #expect(actions == [.publish([firstURL, secondURL])])
        #expect(!coordinator.hasActiveOffer)
        #expect(coordinator.complete(itemID: firstID, url: firstURL).isEmpty)
    }

    @Test @MainActor func testSupersedingOfferCancelsPendingItems() throws {
        let coordinator = IncomingFileOfferCoordinator()
        let oldID = UUID()
        let oldOffer = try makeOffer(ids: [oldID], names: ["old.txt"])
        _ = coordinator.start(offer: oldOffer)

        let newID = UUID()
        let newOffer = try makeOffer(ids: [newID], names: ["new.txt"])
        let actions = coordinator.start(offer: newOffer)
        #expect(actions.count == 2)
        guard case .cancel(let cancel) = actions[0],
              case .request(let request) = actions[1] else {
            Issue.record("expected cancel then request")
            return
        }
        #expect(cancel.offerID == oldOffer.id)
        #expect(cancel.itemIDs == [oldID])
        #expect(request.offerID == newOffer.id)
        #expect(request.itemIDs == [newID])
    }

    @Test @MainActor func testPeerCancelPublishesReadyRemainder() throws {
        let coordinator = IncomingFileOfferCoordinator()
        let firstID = UUID()
        let secondID = UUID()
        let offer = try makeOffer(ids: [firstID, secondID], names: ["a.txt", "b.txt"])
        _ = coordinator.start(offer: offer)
        let firstURL = URL(fileURLWithPath: "/tmp/a.txt")
        #expect(coordinator.complete(itemID: firstID, url: firstURL).isEmpty)

        let actions = coordinator.cancel(offerID: offer.id, itemIDs: [secondID])
        #expect(actions == [.publish([firstURL])])
        #expect(!coordinator.hasActiveOffer)
    }

    @Test @MainActor func testAllItemsFailedOrCancelledDropsWithoutPublish() throws {
        let coordinator = IncomingFileOfferCoordinator()
        let itemID = UUID()
        let offer = try makeOffer(ids: [itemID], names: ["a.txt"])
        _ = coordinator.start(offer: offer)

        let actions = coordinator.cancel(offerID: offer.id, itemIDs: [itemID])
        guard case .drop = actions.first else {
            Issue.record("expected drop action")
            return
        }
        #expect(actions.count == 1)
        #expect(!coordinator.hasActiveOffer)
    }

    @Test @MainActor func testExpiryDropsAndCancelsPending() throws {
        let coordinator = IncomingFileOfferCoordinator()
        let itemID = UUID()
        let offer = try makeOffer(ids: [itemID], names: ["a.txt"])
        let start = Date()
        _ = coordinator.start(offer: offer, now: start)

        #expect(coordinator.expire(now: start.addingTimeInterval(10)).isEmpty)
        let actions = coordinator.expire(now: start.addingTimeInterval(91))
        #expect(actions.count == 2)
        guard case .cancel(let cancel) = actions[0],
              case .drop = actions[1] else {
            Issue.record("expected cancel then drop")
            return
        }
        #expect(cancel.offerID == offer.id)
        #expect(cancel.itemIDs == [itemID])
        #expect(!coordinator.hasActiveOffer)
    }
}
