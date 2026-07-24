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
        var first = coordinator.ResolveAsync(itemId); var second = coordinator.ResolveAsync(itemId);
        Assert.AreEqual(1, calls); Assert.IsFalse(first.IsCompleted);
        coordinator.Complete(itemId, "C:\\cache\\a.txt");
        Assert.AreEqual("C:\\cache\\a.txt", await first); Assert.AreEqual("C:\\cache\\a.txt", await second);
    }

    [TestMethod]
    public async Task CancelWakesPendingPaste()
    {
        var offerId = Guid.NewGuid(); var itemId = Guid.NewGuid(); var coordinator = new LazyFilePasteCoordinator();
        coordinator.Install(new FileClipboardOffer(offerId, [new FileClipboardItem(itemId, "a.txt", FileClipboardItemKind.File, 1)]), _ => { });
        var pending = coordinator.ResolveAsync(itemId); coordinator.Cancel(new FileClipboardRequest(offerId, [itemId]));
        Assert.IsNull(await pending);
    }
}
