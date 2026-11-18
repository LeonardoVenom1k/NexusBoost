namespace NexusBoost.Services;

public sealed class CleanupService
{
    private readonly string[] _safeRoots = [Path.GetTempPath()];

    public Task<CleanupScan> ScanAsync() => Task.Run(() =>
    {
        long bytes = 0;
        var files = new List<string>();
        var threshold = DateTime.UtcNow.AddDays(-7);

        foreach (var root in _safeRoots.Where(Directory.Exists))
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        var info = new FileInfo(path);
                        if (info.LastWriteTimeUtc >= threshold) continue;
                        bytes += info.Length;
                        files.Add(path);
                    }
                    catch { }
                }
            }
            catch { }
        }

        return new CleanupScan(bytes, files);
    });

    public Task<CleanupResult> CleanAsync(CleanupScan scan) => Task.Run(() =>
    {
        long freed = 0;
        var count = 0;
        foreach (var path in scan.Files)
        {
            try
            {
                var info = new FileInfo(path);
                var length = info.Length;
                info.Delete();
                freed += length;
                count++;
            }
            catch { }
        }
        return new CleanupResult(freed, count);
    });
}

public sealed record CleanupScan(long Bytes, IReadOnlyList<string> Files);
public sealed record CleanupResult(long BytesFreed, int FilesDeleted);

