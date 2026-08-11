using System.IO.Compression;
using InputLeap.Windows;

namespace InputLeap.Windows.Tests;

[TestClass]
public sealed class SafeDirectoryArchiveTests
{
    [TestMethod]
    public void CreatesAndExtractsOneDirectoryRoot()
    {
        var temp = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N"));
        try
        {
            var source = Path.Combine(temp, "Project"); Directory.CreateDirectory(source); File.WriteAllText(Path.Combine(source, "note.txt"), "ok");
            var archive = Path.Combine(temp, "project.zip"); SafeDirectoryArchive.Create(source, archive);
            var extracted = SafeDirectoryArchive.ExtractSingleRoot(archive, Path.Combine(temp, "out"), "Project");
            Assert.AreEqual("ok", File.ReadAllText(Path.Combine(extracted, "note.txt")));
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    [TestMethod]
    public void RejectsArchiveTraversal()
    {
        var temp = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
        try
        {
            var archive = Path.Combine(temp, "bad.zip"); using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create)) { using var writer = new StreamWriter(zip.CreateEntry("Project/../evil.txt").Open()); writer.Write("bad"); }
            Assert.Throws<InvalidDataException>(() => SafeDirectoryArchive.ExtractSingleRoot(archive, Path.Combine(temp, "out"), "Project"));
        }
        finally { Directory.Delete(temp, true); }
    }

    [TestMethod]
    public void RejectsArchiveSymbolicLinks()
    {
        var temp = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
        try
        {
            var archive = Path.Combine(temp, "link.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create)) zip.CreateEntry("Project/link").ExternalAttributes = unchecked((int)0xA0000000);
            Assert.Throws<InvalidDataException>(() => SafeDirectoryArchive.ExtractSingleRoot(archive, Path.Combine(temp, "out"), "Project"));
        }
        finally { Directory.Delete(temp, true); }
    }

    [TestMethod]
    [DataRow("Project\\..\\escape/")]
    [DataRow("Project/file.txt:stream")]
    public void RejectsWindowsSpecificUnsafePaths(string entryName)
    {
        var temp = Path.Combine(Path.GetTempPath(), "InputLeapTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
        try
        {
            var archive = Path.Combine(temp, "unsafe.zip"); using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create)) zip.CreateEntry(entryName);
            Assert.Throws<InvalidDataException>(() => SafeDirectoryArchive.ExtractSingleRoot(archive, Path.Combine(temp, "out"), "Project"));
        }
        finally { Directory.Delete(temp, true); }
    }
}
