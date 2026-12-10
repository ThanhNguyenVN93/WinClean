using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.IO.Enumeration;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class QuickSearchResult
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsFolder { get; init; }
    public long Size { get; init; } = -1;
    public DateTime LastWriteTimeUtc { get; init; }
    public int Score { get; init; }
}

/// <summary>Tìm file/thư mục theo tên &amp; bộ lọc nâng cao (ext:, in:, size:, modified:, type:, re:, -loại trừ).
/// Nếu máy đã cài Everything (voidtools) thì dùng ngầm "es.exe" để trả kết quả tức thì; nếu không có (hoặc
/// truy vấn dùng bộ lọc nâng cao khi index riêng đã sẵn sàng), dùng index riêng lưu nhị phân nén gzip +
/// cập nhật tăng dần theo thời gian thực qua FileSystemWatcher.</summary>
public static class QuickSearchService
{
    private const int MaxResults = 500;
    private const int CacheFormatVersion = 2;
    private static readonly TimeSpan MaxIndexAge = TimeSpan.FromHours(24);

    private static string IndexFilePath => Path.Combine(AppDataService.AppDir, "quicksearch_index.bin.gz");

    private static readonly object _indexLock = new();
    private static List<QuickSearchResult>? _ownIndex;
    private static string? _everythingEsPath;
    private static bool _everythingChecked;
    private static Task? _backgroundTask;
    private static CancellationTokenSource? _buildCts;

    private enum DeltaKind { Upsert, Delete, Rename }
    private readonly record struct IndexDelta(DeltaKind Kind, string Path, string? OldPath, bool IsFolder);

    private static readonly ConcurrentQueue<IndexDelta> _pendingDeltas = new();
    private static readonly List<FileSystemWatcher> _watchers = new();
    private static System.Threading.Timer? _flushTimer;
    private static bool _watchersStarted;

    public static bool IsOwnIndexBuilt
    {
        get { lock (_indexLock) return _ownIndex != null; }
    }

    public static bool IsIndexing => _backgroundTask != null && !_backgroundTask.IsCompleted;

    /// <summary>Số mục đã quét được tính tới hiện tại trong lần build index gần nhất.</summary>
    public static int IndexedCount { get; private set; }

    /// <summary>Gọi 1 lần khi app khởi động (ở background thread): nạp cache nhị phân nếu còn mới,
    /// nếu chưa có hoặc quá 24h thì quét nền; đồng thời bật FileSystemWatcher cập nhật tăng dần.</summary>
    public static void StartBackgroundInit()
    {
        CleanupLegacyCacheFiles();

        bool loaded = TryLoadIndexFromDisk(out DateTime savedAt);
        bool stale = !loaded || DateTime.UtcNow - savedAt > MaxIndexAge;

        if (loaded)
            StartWatchers();

        if (stale)
            StartBackgroundRebuild();

        if (TryFindEverything()) EnsureEverythingRunning();
    }

    public static Task StartBackgroundRebuild()
    {
        _buildCts?.Cancel();
        var cts = new CancellationTokenSource();
        _buildCts = cts;

        _backgroundTask = Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            AppDataService.WriteLog("QuickSearch", "BuildIndexStart", "Bắt đầu quét index nền.");
            BuildOwnIndex(onProgress: null, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                SaveIndexToDisk();
                StartWatchers();
            }
            sw.Stop();
            AppDataService.WriteLog("QuickSearch", "BuildIndexDone", $"Xong sau {sw.Elapsed.TotalSeconds:N1}s, {IndexedCount:N0} mục.");
        });

        return _backgroundTask;
    }

    private static void CleanupLegacyCacheFiles()
    {
        try
        {
            foreach (var name in new[] { "quicksearch_index.json", "quicksearch_index.json.gz" })
            {
                string oldPath = Path.Combine(AppDataService.AppDir, name);
                if (File.Exists(oldPath)) File.Delete(oldPath);
            }
        }
        catch { }
    }

    private static void EnsureEverythingRunning()
    {
        try
        {
            var existing = Process.GetProcessesByName("Everything");
            try
            {
                if (existing.Length > 0) return;
            }
            finally
            {
                foreach (var p in existing) p.Dispose();
            }

            string? dir = Path.GetDirectoryName(_everythingEsPath);
            if (string.IsNullOrEmpty(dir)) return;
            string exePath = Path.Combine(dir, "Everything.exe");
            if (!File.Exists(exePath)) return;

            Process.Start(new ProcessStartInfo(exePath, "-startup")
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
        }
        catch { }
    }

    /// <summary>Dò xem máy có "es.exe" (command-line client của Everything) trong PATH hoặc thư mục cài đặt mặc định không.</summary>
    public static bool TryFindEverything()
    {
        if (_everythingChecked) return _everythingEsPath != null;
        _everythingChecked = true;

        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Everything", "es.exe"),
            Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? "", "Everything", "es.exe"),
        };
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
            {
                _everythingEsPath = candidate;
                return true;
            }
        }

        try
        {
            var psi = new ProcessStartInfo("where.exe", "es.exe")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi);
            string output = proc!.StandardOutput.ReadToEnd();
            proc.WaitForExit(2000);
            string firstLine = output.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
            if (firstLine.Length > 0 && File.Exists(firstLine))
            {
                _everythingEsPath = firstLine;
                return true;
            }
        }
        catch { }

        return false;
    }

    public static List<QuickSearchResult> SearchViaEverything(string query, CancellationToken token)
    {
        var parsed = QuickSearchQuery.Parse(query);

        // Nếu truy vấn có toán tử nâng cao (ext:, size:, modified:, -loại trừ, re:...) và index riêng đã sẵn sàng,
        // dùng trực tiếp index riêng để lọc chính xác và tức thì.
        if (parsed.HasAdvancedOperators && IsOwnIndexBuilt)
            return SearchOwnIndex(query, token);

        string esTerm = parsed.HasAdvancedOperators ? parsed.ToEverythingQuery() : query;
        if (string.IsNullOrWhiteSpace(esTerm))
            return IsOwnIndexBuilt ? SearchOwnIndex(query, token) : new List<QuickSearchResult>();

        var rawResults = new List<QuickSearchResult>();
        string safeQuery = System.Text.RegularExpressions.Regex.Replace(esTerm, @"(\\+)$", "$1$1");
        var psi = new ProcessStartInfo(_everythingEsPath!)
        {
            Arguments = $"-n {MaxResults} -full-path-and-name {safeQuery}",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            StandardOutputEncoding = new UTF8Encoding(false, false),
            CreateNoWindow = true,
        };
        using var proc = Process.Start(psi)!;
        string? line;
        while ((line = proc.StandardOutput.ReadLine()) != null)
        {
            if (token.IsCancellationRequested) { try { proc.Kill(); } catch { } break; }
            if (string.IsNullOrWhiteSpace(line)) continue;

            bool isFolder = Directory.Exists(line);
            long size = -1;
            DateTime mtime = default;
            if (isFolder)
            {
                try { mtime = Directory.GetLastWriteTimeUtc(line); } catch { }
            }
            else
            {
                if (!File.Exists(line)) continue;
                try
                {
                    var fi = new FileInfo(line);
                    size = fi.Length;
                    mtime = fi.LastWriteTimeUtc;
                }
                catch { }
            }

            rawResults.Add(new QuickSearchResult
            {
                Path = line,
                Name = Path.GetFileName(line.TrimEnd('\\')),
                IsFolder = isFolder,
                Size = size,
                LastWriteTimeUtc = mtime,
            });
        }
        proc.WaitForExit(2000);

        return RankAndFilter(rawResults, parsed, token);
    }

    /// <summary>Quét toàn bộ ổ cứng cố định bằng FileSystemEnumerable (1 syscall lấy cả Tên, Size, LastWriteTimeUtc).</summary>
    public static void BuildOwnIndex(Action<int>? onProgress, CancellationToken token)
    {
        var list = new List<QuickSearchResult>(16384);
        int count = 0;
        IndexedCount = 0;

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            var stack = new Stack<string>();
            stack.Push(drive.RootDirectory.FullName);

            while (stack.Count > 0)
            {
                if (token.IsCancellationRequested)
                {
                    lock (_indexLock) _ownIndex = list;
                    return;
                }

                string dir = stack.Pop();
                try
                {
                    var enumerable = new FileSystemEnumerable<QuickSearchResult>(
                        dir,
                        (ref FileSystemEntry entry) => new QuickSearchResult
                        {
                            Path = entry.ToFullPath(),
                            Name = entry.FileName.ToString(),
                            IsFolder = entry.IsDirectory,
                            Size = entry.IsDirectory ? -1 : entry.Length,
                            LastWriteTimeUtc = entry.LastWriteTimeUtc.UtcDateTime,
                        },
                        new EnumerationOptions
                        {
                            IgnoreInaccessible = true,
                            AttributesToSkip = FileAttributes.ReparsePoint,
                        })
                    {
                        ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                        {
                            if (!entry.IsDirectory) return true;
                            return !entry.FileName.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) &&
                                   !entry.FileName.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase);
                        }
                    };

                    foreach (var item in enumerable)
                    {
                        if (token.IsCancellationRequested)
                        {
                            lock (_indexLock) _ownIndex = list;
                            return;
                        }

                        list.Add(item);
                        if (item.IsFolder) stack.Push(item.Path);
                        count++;
                        if (count % 2000 == 0) { IndexedCount = count; onProgress?.Invoke(count); }
                    }
                }
                catch { }
            }
        }

        IndexedCount = count;
        onProgress?.Invoke(count);
        lock (_indexLock) _ownIndex = list;
    }

    public static void SaveIndexToDisk()
    {
        List<QuickSearchResult>? snapshot;
        lock (_indexLock) snapshot = _ownIndex?.ToList();
        if (snapshot == null) return;

        string tmpPath = IndexFilePath + ".tmp";
        try
        {
            Directory.CreateDirectory(AppDataService.AppDir);
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
            using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
            using (var bw = new BinaryWriter(gz, Encoding.UTF8))
            {
                bw.Write(CacheFormatVersion);
                bw.Write(DateTime.UtcNow.Ticks);
                bw.Write(snapshot.Count);
                foreach (var item in snapshot)
                {
                    bw.Write(item.Path);
                    bw.Write(item.IsFolder);
                    bw.Write(item.Size);
                    bw.Write(item.LastWriteTimeUtc.Ticks);
                }
            }
            File.Copy(tmpPath, IndexFilePath, overwrite: true);
            File.Delete(tmpPath);
        }
        catch (Exception ex)
        {
            AppDataService.WriteLog("QuickSearch", "SaveIndexFailed", $"{IndexFilePath}: {ex.Message}", LogLevel.Error);
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
        }
    }

    private static bool TryLoadIndexFromDisk(out DateTime savedAtUtc)
    {
        savedAtUtc = default;
        try
        {
            if (!File.Exists(IndexFilePath)) return false;
            using var fs = new FileStream(IndexFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var br = new BinaryReader(gz, Encoding.UTF8);

            int version = br.ReadInt32();
            if (version != CacheFormatVersion) return false;

            savedAtUtc = new DateTime(br.ReadInt64(), DateTimeKind.Utc);
            int count = br.ReadInt32();
            if (count < 0) return false;

            var items = new List<QuickSearchResult>(count);
            for (int i = 0; i < count; i++)
            {
                string path = br.ReadString();
                bool isFolder = br.ReadBoolean();
                long size = br.ReadInt64();
                var mtime = new DateTime(br.ReadInt64(), DateTimeKind.Utc);
                items.Add(new QuickSearchResult
                {
                    Path = path,
                    Name = Path.GetFileName(path.TrimEnd('\\')),
                    IsFolder = isFolder,
                    Size = size,
                    LastWriteTimeUtc = mtime,
                });
            }

            lock (_indexLock) _ownIndex = items;
            IndexedCount = items.Count;
            return true;
        }
        catch (Exception ex)
        {
            AppDataService.WriteLog("QuickSearch", "LoadIndexFailed", $"{IndexFilePath}: {ex.Message}", LogLevel.Error);
            return false;
        }
    }

    /// <summary>Xóa cache (RAM + file cache) để quét lại từ đầu — dùng cho nút "Làm mới index" trên UI.</summary>
    public static void InvalidateOwnIndex()
    {
        _buildCts?.Cancel();
        lock (_indexLock) _ownIndex = null;
        IndexedCount = 0;
        try { if (File.Exists(IndexFilePath)) File.Delete(IndexFilePath); } catch { }
    }

    public static void RemoveFromOwnIndex(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        lock (_indexLock)
        {
            if (_ownIndex == null) return;
            _ownIndex.RemoveAll(r =>
                string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase) ||
                r.Path.StartsWith(path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
        }
    }

    public static List<QuickSearchResult> SearchOwnIndex(string query, CancellationToken token = default)
    {
        FlushPendingDeltas();
        List<QuickSearchResult>? snapshot;
        lock (_indexLock) snapshot = _ownIndex;
        if (snapshot == null || snapshot.Count == 0) return new List<QuickSearchResult>();

        var parsed = QuickSearchQuery.Parse(query);
        return RankAndFilter(snapshot, parsed, token);
    }

    private static List<QuickSearchResult> RankAndFilter(IEnumerable<QuickSearchResult> source, QuickSearchQuery parsed, CancellationToken token = default)
    {
        var matches = new List<QuickSearchResult>();
        foreach (var item in source)
        {
            if (token.IsCancellationRequested) break;
            if (parsed.TryMatchAndScore(item, out int score))
            {
                matches.Add(new QuickSearchResult
                {
                    Path = item.Path,
                    Name = item.Name,
                    IsFolder = item.IsFolder,
                    Size = item.Size,
                    LastWriteTimeUtc = item.LastWriteTimeUtc,
                    Score = score,
                });
            }
        }

        return matches
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxResults)
            .ToList();
    }

    /// <summary>Chờ job build/nạp index nền (nếu đang chạy) hoàn tất.</summary>
    public static async Task WaitForIndexAsync()
    {
        if (_backgroundTask != null) await _backgroundTask;
    }

    private static void StartWatchers()
    {
        lock (_watchers)
        {
            if (_watchersStarted) return;
            _watchersStarted = true;

            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
            {
                try
                {
                    var w = new FileSystemWatcher(drive.RootDirectory.FullName)
                    {
                        IncludeSubdirectories = true,
                        InternalBufferSize = 32768,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                        EnableRaisingEvents = true,
                    };
                    w.Created += (_, e) => EnqueueDelta(DeltaKind.Upsert, e.FullPath, null);
                    w.Changed += (_, e) => EnqueueDelta(DeltaKind.Upsert, e.FullPath, null);
                    w.Deleted += (_, e) => EnqueueDelta(DeltaKind.Delete, e.FullPath, null);
                    w.Renamed += (_, e) => EnqueueDelta(DeltaKind.Rename, e.FullPath, e.OldFullPath);
                    _watchers.Add(w);
                }
                catch { }
            }

            _flushTimer = new System.Threading.Timer(_ => FlushPendingDeltas(), null, 2000, 2000);
        }
    }

    private static bool ShouldIgnoreWatcherPath(string path)
    {
        return path.Contains("\\$RECYCLE.BIN\\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains("\\System Volume Information\\", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(AppDataService.AppDir, StringComparison.OrdinalIgnoreCase);
    }

    private static void EnqueueDelta(DeltaKind kind, string path, string? oldPath)
    {
        if (ShouldIgnoreWatcherPath(path)) return;
        bool isFolder = Directory.Exists(path);
        _pendingDeltas.Enqueue(new IndexDelta(kind, path, oldPath, isFolder));
    }

    private static void FlushPendingDeltas()
    {
        if (_pendingDeltas.IsEmpty) return;

        var batch = new List<IndexDelta>();
        while (batch.Count < 2000 && _pendingDeltas.TryDequeue(out var d))
            batch.Add(d);

        if (batch.Count == 0) return;

        lock (_indexLock)
        {
            if (_ownIndex == null) return;

            var byPath = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _ownIndex.Count; i++)
                byPath[_ownIndex[i].Path] = i;

            foreach (var d in batch)
            {
                if (d.Kind == DeltaKind.Delete)
                {
                    if (byPath.TryGetValue(d.Path, out int idx))
                    {
                        _ownIndex[idx] = null!;
                        byPath.Remove(d.Path);
                    }
                }
                else if (d.Kind == DeltaKind.Rename && d.OldPath != null)
                {
                    if (byPath.TryGetValue(d.OldPath, out int oldIdx))
                    {
                        _ownIndex[oldIdx] = null!;
                        byPath.Remove(d.OldPath);
                    }
                    UpsertPath(_ownIndex, byPath, d.Path);
                }
                else
                {
                    UpsertPath(_ownIndex, byPath, d.Path);
                }
            }

            _ownIndex.RemoveAll(r => r == null);
            IndexedCount = _ownIndex.Count;
        }
    }

    private static void UpsertPath(List<QuickSearchResult> list, Dictionary<string, int> byPath, string path)
    {
        bool isFolder = Directory.Exists(path);
        long size = -1;
        DateTime mtime = default;

        if (isFolder)
        {
            try { mtime = Directory.GetLastWriteTimeUtc(path); } catch { }
        }
        else if (File.Exists(path))
        {
            try
            {
                var fi = new FileInfo(path);
                size = fi.Length;
                mtime = fi.LastWriteTimeUtc;
            }
            catch { }
        }
        else
        {
            return;
        }

        var item = new QuickSearchResult
        {
            Path = path,
            Name = Path.GetFileName(path.TrimEnd('\\')),
            IsFolder = isFolder,
            Size = size,
            LastWriteTimeUtc = mtime,
        };

        if (byPath.TryGetValue(path, out int idx))
            list[idx] = item;
        else
        {
            byPath[path] = list.Count;
            list.Add(item);
        }
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 0) return "—";
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:N1} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:N1} MB";
        double gb = mb / 1024.0;
        return $"{gb:N2} GB";
    }
}
