using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class DelayedFileDropDataObjectTests
{
    [TestMethod]
    public void ResolvesFilesOnlyWhenShellRequestsCfHDrop()
    {
        var calls = 0; var data = new DelayedFileDropDataObject(() => { calls++; return Task.FromResult<IReadOnlyList<string>>(["C:\\cache\\a.txt"]); });
        Assert.AreEqual(0, calls);
        var format = new FORMATETC { cfFormat = 15, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
        data.GetData(ref format, out var medium);
        try { Assert.AreEqual(1, calls); Assert.AreEqual(TYMED.TYMED_HGLOBAL, medium.tymed); Assert.AreNotEqual(0, medium.unionmember); }
        finally { Marshal.FreeHGlobal(medium.unionmember); }
    }

    [TestMethod]
    public void FormatEnumerationAllowsNullFetchedCountForSingleItem()
    {
        var data = new DelayedFileDropDataObject(() => Task.FromResult<IReadOnlyList<string>>([]));
        var formats = new FORMATETC[1];
        var result = data.EnumFormatEtc(DATADIR.DATADIR_GET).Next(1, formats, null!);
        Assert.AreEqual(0, result);
        Assert.AreEqual(15, formats[0].cfFormat);
        Assert.AreEqual(TYMED.TYMED_HGLOBAL, formats[0].tymed);
    }

    [TestMethod]
    public void AdvertisesAsyncExtractionByDefault()
    {
        IDataObjectAsyncCapability data = new DelayedFileDropDataObject(() => Task.FromResult<IReadOnlyList<string>>([]));
        data.GetAsyncMode(out var asyncMode);
        Assert.IsTrue(asyncMode);
    }

    [TestMethod]
    public void ExposesShellAsyncOperationState()
    {
        IDataObjectAsyncCapability data = new DelayedFileDropDataObject(() => Task.FromResult<IReadOnlyList<string>>([]));
        data.SetAsyncMode(true); data.GetAsyncMode(out var asyncMode); Assert.IsTrue(asyncMode);
        data.StartOperation(0); data.InOperation(out var active); Assert.IsTrue(active);
        data.EndOperation(0, 0, 0); data.InOperation(out active); Assert.IsFalse(active);
    }
}
