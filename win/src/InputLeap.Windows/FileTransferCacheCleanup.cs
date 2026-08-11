namespace InputLeap.Windows;

public static class FileTransferCacheCleanup
{
    public static void CleanStale(string root, TimeSpan retention, DateTime utcNow)
    {
        if (!Directory.Exists(root)) return;
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(path => path.Length))
            {
                try { if (utcNow - Directory.GetLastWriteTimeUtc(directory) > retention) Directory.Delete(directory, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
