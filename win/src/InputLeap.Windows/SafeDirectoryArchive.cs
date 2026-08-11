using System.IO.Compression;

namespace InputLeap.Windows;

public static class SafeDirectoryArchive
{
    public static void Create(string sourceDirectory, string zipPath)
    {
        var source = Path.GetFullPath(sourceDirectory);
        var root = new DirectoryInfo(source);
        if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Directory source is unsafe.");
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var path in Directory.EnumerateFileSystemEntries(source, "*", SearchOption.AllDirectories).Prepend(source))
        {
            var info = new FileInfo(path);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Reparse points are not transferable.");
            var relative = Path.GetRelativePath(Path.GetDirectoryName(source)!, path).Replace(Path.DirectorySeparatorChar, '/');
            if (Directory.Exists(path)) { archive.CreateEntry(relative.TrimEnd('/') + "/"); continue; }
            archive.CreateEntryFromFile(path, relative, CompressionLevel.Optimal);
        }
    }

    public static string ExtractSingleRoot(string zipPath, string destinationDirectory, string expectedRoot)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var prefix = expectedRoot + "/";
        if (archive.Entries.Count == 0 || archive.Entries.Any(entry => !IsSafe(entry, prefix))) throw new InvalidDataException("Archive does not contain exactly the offered directory.");
        var root = Path.Combine(Path.GetFullPath(destinationDirectory), expectedRoot);
        Directory.CreateDirectory(root);
        foreach (var entry in archive.Entries)
        {
            var path = Path.GetFullPath(Path.Combine(destinationDirectory, entry.FullName));
            if (!path.Equals(root, StringComparison.OrdinalIgnoreCase) && !path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Archive traversal detected.");
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); entry.ExtractToFile(path, false);
        }
        return root;
    }

    private static bool IsSafe(ZipArchiveEntry entry, string prefix)
    {
        var path = entry.FullName.Replace('\\', '/'); var attributes = unchecked((uint)entry.ExternalAttributes); var unixType = attributes >> 28;
        return unixType is 0 or 4 or 8 && (attributes & (uint)FileAttributes.ReparsePoint) == 0
            && path.StartsWith(prefix, StringComparison.Ordinal) && !Path.IsPathRooted(path)
            && !path.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(part => part is "." or ".." || part.Contains(':'));
    }
}
