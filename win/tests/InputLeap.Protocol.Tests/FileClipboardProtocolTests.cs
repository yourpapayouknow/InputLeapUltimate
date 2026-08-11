using InputLeap.Protocol;

namespace InputLeap.Protocol.Tests;

[TestClass]
public sealed class FileClipboardProtocolTests
{
    [TestMethod]
    public void OfferRequestAndCancelRoundTrip()
    {
        var offerId = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        var itemId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var item = new FileClipboardItem(itemId, "报告.pdf", FileClipboardItemKind.File, 42, 1_700_000_000_000);
        var offer = FileClipboardMessage.FromOffer(new FileClipboardOffer(offerId, [item]));
        var request = FileClipboardMessage.FromRequest(new FileClipboardRequest(offerId, [itemId]));
        var cancel = FileClipboardMessage.FromCancel(new FileClipboardRequest(offerId, [itemId]));
        CollectionAssert.AreEqual(offer.Encode(), FileClipboardMessage.Decode(offer.Encode()).Encode());
        CollectionAssert.AreEqual(request.Encode(), FileClipboardMessage.Decode(request.Encode()).Encode());
        CollectionAssert.AreEqual(cancel.Encode(), FileClipboardMessage.Decode(cancel.Encode()).Encode());
        var fixtures = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "file-clipboard-wire.txt")).Select(line => line.Split('=', 2)[1]).ToArray();
        CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes(fixtures[0]), offer.Encode());
        CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes(fixtures[1]), request.Encode());
        CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes(fixtures[2]), cancel.Encode());
    }

    [TestMethod]
    public void NamesAndDirectoryArchivesAreValidated()
    {
        Assert.Throws<FileClipboardException>(() => new FileClipboardItem(Guid.NewGuid(), "C:\\source.txt", FileClipboardItemKind.File, 1));
        Assert.Throws<FileClipboardException>(() => new FileClipboardItem(Guid.NewGuid(), "Project", FileClipboardItemKind.Directory, 0));
        Assert.Throws<FileClipboardException>(() => new FileClipboardItem(Guid.NewGuid(), "plain.txt", FileClipboardItemKind.File, 1, archiveFormat: FileClipboardArchiveFormat.Zip));
        var directory = new FileClipboardItem(Guid.NewGuid(), "Project", FileClipboardItemKind.Directory, 0, archiveFormat: FileClipboardArchiveFormat.Zip);
        var offer = FileClipboardMessage.FromOffer(new FileClipboardOffer(Guid.NewGuid(), [directory]));
        CollectionAssert.AreEqual(offer.Encode(), FileClipboardMessage.Decode(offer.Encode()).Encode());
    }
}
