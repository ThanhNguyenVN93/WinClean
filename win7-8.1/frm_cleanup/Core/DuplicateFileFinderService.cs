using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class DuplicateFileInfo
{
    public string Path { get; init; } = "";
    public long Size { get; init; }
    public DateTime LastWriteTime { get; init; }
}

public sealed class DuplicateGroup
{
    public string Hash { get; init; } = "";
    public long FileSize { get; init; }
    public List<DuplicateFileInfo> Files { get; init; } = new();
    public long WastedBytes => FileSize * (Files.Count - 1);
}

public static class DuplicateFileFinderService
{
    public static Task<List<DuplicateGroup>> ScanAsync(IEnumerable<string> rootFolders, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sizeGroups = new Dictionary<long, List<string>>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var root in rootFolders)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

                foreach (var file in AppDataService.SafeEnumerateFiles(root, "*", ct))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!seenPaths.Add(file)) continue;

                    long size;
                    try { size = new FileInfo(file).Length; }
                    catch { continue; }
                    if (size <= 0) continue;

                    if (!sizeGroups.TryGetValue(size, out var list))
                    {
                        list = new List<string>();
                        sizeGroups[size] = list;
                    }
                    list.Add(file);
                }
            }

            var result = new List<DuplicateGroup>();

            foreach (var (size, candidates) in sizeGroups)
            {
                if (candidates.Count < 2) continue;

                var hashGroups = new Dictionary<string, List<string>>();
                foreach (var file in candidates)
                {
                    ct.ThrowIfCancellationRequested();
                    string? hash = ComputeHash(file);
                    if (hash is null) continue;

                    if (!hashGroups.TryGetValue(hash, out var hashList))
                    {
                        hashList = new List<string>();
                        hashGroups[hash] = hashList;
                    }
                    hashList.Add(file);
                }

                foreach (var (hash, matchedFiles) in hashGroups)
                {
                    if (matchedFiles.Count < 2) continue;

                    var files = matchedFiles
                        .Select(f =>
                        {
                            DateTime mtime = DateTime.MinValue;
                            long actualSize = size;
                            try
                            {
                                var fi = new FileInfo(f);
                                actualSize = fi.Length;
                                mtime = fi.LastWriteTime;
                            }
                            catch { }
                            return new DuplicateFileInfo { Path = f, Size = actualSize, LastWriteTime = mtime };
                        })
                        .OrderByDescending(f => f.LastWriteTime)
                        .ToList();

                    result.Add(new DuplicateGroup { Hash = hash, FileSize = size, Files = files });
                }
            }

            return result.OrderByDescending(g => g.WastedBytes).ToList();
        }, ct);
    }

    private static string? ComputeHash(string path)
    {
        try
        {
            using var md5 = MD5.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(md5.ComputeHash(stream)).Replace("-", "");
        }
        catch
        {
            return null;
        }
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
