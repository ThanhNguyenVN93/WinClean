using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class LargeFileInfo
{
    public string Path { get; init; } = "";
    public long Size { get; init; }
    public DateTime LastWriteTime { get; init; }
}

public static class LargeFileFinderService
{
    public static Task<List<LargeFileInfo>> ScanAsync(IEnumerable<string> rootFolders, long minSizeBytes, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var results = new List<LargeFileInfo>();

            foreach (var root in rootFolders)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories);
                }
                catch
                {
                    continue;
                }

                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var fi = new FileInfo(file);
                        if (fi.Length >= minSizeBytes)
                        {
                            results.Add(new LargeFileInfo { Path = file, Size = fi.Length, LastWriteTime = fi.LastWriteTime });
                        }
                    }
                    catch
                    {
                        // skip inaccessible files
                    }
                }
            }

            return results.OrderByDescending(f => f.Size).ToList();
        }, ct);
    }

    public static (int Deleted, long FreedBytes, int Failed) DeleteFiles(IEnumerable<string> paths)
    {
        int deleted = 0, failed = 0;
        long freed = 0;

        foreach (var path in paths)
        {
            try
            {
                long size = new FileInfo(path).Length;
                File.Delete(path);
                deleted++;
                freed += size;
            }
            catch
            {
                failed++;
            }
        }

        return (deleted, freed, failed);
    }
}
