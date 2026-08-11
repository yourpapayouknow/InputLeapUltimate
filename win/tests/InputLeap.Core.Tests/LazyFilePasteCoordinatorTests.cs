using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Core.Tests;

[TestClass]
public sealed class LazyFilePasteCoordinatorTests
{
    [TestMethod]
    public async Task RequestOccursOnlyOnFirstResolveAndWaitsForMatchingTransfer()
    {
        var offerId = Guid.NewGuid(); var itemId = Guid.NewGuid(); var calls = 0;
        var coordinator = new LazyFilePasteCoordinator();
        coordinator.Install(new FileClipboardOffer(offerId, [new FileClipboardItem(itemId, "a.txt", FileClipboardItemKind.File, 1)]), _ => calls++);
        Assert.AreEqual("a.txt", coordinator.Item(itemId)?.Name);
        var first = coordinator.ResolveAsync(itemId); var second = coordinator.ResolveAsync(itemId);
        Assert.AreEqual(1, calls); Assert.IsFalse(first.IsCompleted);
        coordinator.Complete(itemId, "C:\\cache\\a.txt");
        Assert.AreEqual("C:\\cache\\a.txt", await first); Assert.AreEqual("C:\\cache\\a.txt", await second);
    }

    [TestMethod]
    public async Task CancelWakesPendingPaste()
    {
        var offerId = Guid.NewGuid(); var requestedId = Guid.NewGuid(); var idleId = Guid.NewGuid(); var calls = 0; var coordinator = new LazyFilePasteCoordinator();
        coordinator.Install(new FileClipboardOffer(offerId, [new FileClipboardItem(requestedId, "a.txt", FileClipboardItemKind.File, 1), new FileClipboardItem(idleId, "b.txt", FileClipboardItemKind.File, 1)]), _ => calls++);
        var pending = coordinator.ResolveAsync(requestedId); coordinator.Cancel(new FileClipboardRequest(offerId, [requestedId, idleId]));
        Assert.IsNull(await pending); Assert.IsNull(await coordinator.ResolveAsync(idleId)); Assert.IsNull(coordinator.Item(requestedId)); Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task NewOfferWakesPendingPaste()
    {
        var itemId = Guid.NewGuid(); var coordinator = new LazyFilePasteCoordinator();
        coordinator.Install(new FileClipboardOffer(Guid.NewGuid(), [new FileClipboardItem(itemId, "old.txt", FileClipboardItemKind.File, 1)]), _ => { });
        var pending = coordinator.ResolveAsync(itemId);
        coordinator.Install(new FileClipboardOffer(Guid.NewGuid(), [new FileClipboardItem(Guid.NewGuid(), "new.txt", FileClipboardItemKind.File, 1)]), _ => { });
        Assert.IsNull(await pending);
    }

    [TestMethod]
    public async Task ConnectionLossWakesPendingPaste()
    {
        var itemId = Guid.NewGuid(); var coordinator = new LazyFilePasteCoordinator();
        coordinator.Install(new FileClipboardOffer(Guid.NewGuid(), [new FileClipboardItem(itemId, "a.txt", FileClipboardItemKind.File, 1)]), _ => { });
        var pending = coordinator.ResolveAsync(itemId); coordinator.HandleSessionState(SessionState.Connecting);
        Assert.IsNull(await pending);
    }

    [TestMethod]
    public async Task FailedItemDoesNotCancelOtherItems()
    {
        var failedId = Guid.NewGuid(); var completedId = Guid.NewGuid(); var coordinator = new LazyFilePasteCoordinator();
        coordinator.Install(new FileClipboardOffer(Guid.NewGuid(), [new FileClipboardItem(failedId, "bad", FileClipboardItemKind.Directory, 0, archiveFormat: FileClipboardArchiveFormat.Zip), new FileClipboardItem(completedId, "good.txt", FileClipboardItemKind.File, 1)]), _ => { });
        var failed = coordinator.ResolveAsync(failedId); var completed = coordinator.ResolveAsync(completedId);
        coordinator.Fail(failedId); coordinator.Complete(completedId, "C:\\cache\\good.txt");
        Assert.IsNull(await failed); Assert.AreEqual("C:\\cache\\good.txt", await completed);
    }
}
