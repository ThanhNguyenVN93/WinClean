using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class QuickSearchResult
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsFolder { get; init; }
}

/// <summary>Tìm file/thư mục theo tên. Nếu máy đã cài Everything (voidtools) thì dùng ngầm "es.exe" của nó để
/// trả kết quả tức thì (không cần biết user có cài hay không — tự phát hiện, không cần cấu hình).
/// Nếu không có, fallback sang tự build 1 index nhẹ, lưu cache ra file JSON trong AppData — build ngầm ngay khi
/// app khởi động để lần đầu bấm Quick Search không phải chờ quét từ đầu.</summary>
public static class QuickSearchService
{
    private const int MaxResults = 500;
    private static readonly TimeSpan MaxIndexAge = TimeSpan.FromHours(24);

    private static string IndexFilePath => Path.Combine(AppDataService.AppDir, "quicksearch_index.json.gz");

    private static List<QuickSearchResult>? _ownIndex;
    private static string? _everythingEsPath;
    private static bool _everythingChecked;
    private static Task? _backgroundTask;

    public static bool IsOwnIndexBuilt => _ownIndex != null;
    public static bool IsIndexing => _backgroundTask != null && !_backgroundTask.IsCompleted;

    /// <summary>Số mục đã quét được tính tới hiện tại trong lần build index gần nhất — để UI hiện 1 progress bar nhỏ theo dõi, không cần đợi search mới thấy.</summary>
    public static int IndexedCount { get; private set; }

    /// <summary>Gọi 1 lần khi app khởi động (đã ở background thread, không đụng UI thread): luôn tự nạp/build DB
    /// riêng của tool trước — không phụ thuộc máy có Everything hay không, vì đây là nguồn tìm kiếm chính luôn
    /// phải sẵn sàng. Sau đó mới dò Everything riêng — có thì dùng cho nhanh khi tìm, không có thì đã có sẵn
    /// index riêng từ đầu rồi, không ảnh hưởng gì.</summary>
    public static void StartBackgroundInit()
    {
        try
        {
            string oldPlainPath = Path.Combine(AppDataService.AppDir, "quicksearch_index.json");
            if (File.Exists(oldPlainPath)) File.Delete(oldPlainPath); // dọn cache cũ chưa nén từ bản trước
        }
        catch { }

        bool loaded = TryLoadIndexFromDisk(out DateTime savedAt);
        bool stale = !loaded || DateTime.UtcNow - savedAt > MaxIndexAge;

        if (stale)
        {
            _backgroundTask = Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                AppDataService.WriteLog("QuickSearch", "BuildIndexStart", "Bắt đầu quét index nền lúc app khởi động.");
                BuildOwnIndex(onProgress: null, CancellationToken.None);
                SaveIndexToDisk();
                sw.Stop();
                AppDataService.WriteLog("QuickSearch", "BuildIndexDone", $"Xong sau {sw.Elapsed.TotalSeconds:N1}s, {IndexedCount:N0} mục.");
            });
        }

        if (TryFindEverything()) EnsureEverythingRunning(); // có cài nhưng chưa chạy ngầm thì tự khởi động lên
    }

    /// <summary>Nếu máy có cài Everything nhưng chưa thấy process nào chạy (ví dụ user tắt tray, chưa từng mở),
    /// tự âm thầm khởi động "Everything.exe -startup" — cờ này khiến nó chạy thẳng vào tray, không hiện cửa sổ,
    /// để lần "es.exe" query sau có instance thật để trả kết quả.</summary>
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
        var results = new List<QuickSearchResult>();
        string safeQuery = System.Text.RegularExpressions.Regex.Replace(query.Replace("\"", ""), @"(\\+)$", "$1$1");
        var psi = new ProcessStartInfo(_everythingEsPath!)
        {
            Arguments = $"-n {MaxResults} -full-path-and-name \"{safeQuery}\"",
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
            if (!isFolder && !File.Exists(line)) continue;
            results.Add(new QuickSearchResult { Path = line, Name = Path.GetFileName(line.TrimEnd('\\')), IsFolder = isFolder });
        }
        proc.WaitForExit(2000);
        return results;
    }

    /// <summary>Quét toàn bộ ổ cứng cố định 1 lần, lưu cache trong RAM cho các lần tìm sau. Chạy nền, báo tiến độ theo số file đã quét.</summary>
    public static void BuildOwnIndex(Action<int>? onProgress, CancellationToken token)
    {
        var list = new List<QuickSearchResult>();
        int count = 0;
        IndexedCount = 0;

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            var stack = new Stack<string>();
            stack.Push(drive.RootDirectory.FullName);

            while (stack.Count > 0)
            {
                if (token.IsCancellationRequested) { _ownIndex = list; return; }
                string dir = stack.Pop();

                IEnumerable<string> subDirs;
                try { subDirs = Directory.EnumerateDirectories(dir); }
                catch { continue; }

                foreach (var sub in subDirs)
                {
                    if (token.IsCancellationRequested) { _ownIndex = list; return; }
                    try
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                    }
                    catch { continue; }

                    string name = Path.GetFileName(sub);
                    if (name is "$RECYCLE.BIN" or "System Volume Information") continue;

                    list.Add(new QuickSearchResult { Path = sub, Name = name, IsFolder = true });
                    stack.Push(sub);
                    count++;
                    if (count % 2000 == 0) { IndexedCount = count; onProgress?.Invoke(count); }
                }

                try
                {
                    foreach (var file in Directory.EnumerateFiles(dir))
                    {
                        if (token.IsCancellationRequested) { _ownIndex = list; return; }
                        list.Add(new QuickSearchResult { Path = file, Name = Path.GetFileName(file), IsFolder = false });
                        count++;
                        if (count % 2000 == 0) { IndexedCount = count; onProgress?.Invoke(count); }
                    }
                }
                catch { }
            }
        }

        IndexedCount = count;
        onProgress?.Invoke(count);
        _ownIndex = list;
    }

    private sealed class IndexFile
    {
        public DateTime SavedAtUtc { get; set; }
        public List<QuickSearchResult> Items { get; set; } = new();
    }

    public static void SaveIndexToDisk()
    {
        if (_ownIndex == null) return;
        string tmpPath = IndexFilePath + ".tmp";
        try
        {
            Directory.CreateDirectory(AppDataService.AppDir);
            var payload = new IndexFile { SavedAtUtc = DateTime.UtcNow, Items = _ownIndex };
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write))
            using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
            {
                JsonSerializer.Serialize(gz, payload); // ghi thẳng ra stream + nén gzip, tránh dựng 1 string khổng lồ trong RAM (index có thể vài triệu mục)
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
            using var fs = new FileStream(IndexFilePath, FileMode.Open, FileAccess.Read);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            var payload = JsonSerializer.Deserialize<IndexFile>(gz);
            if (payload == null) return false;
            _ownIndex = payload.Items;
            savedAtUtc = payload.SavedAtUtc;
            return true;
        }
        catch (Exception ex)
        {
            AppDataService.WriteLog("QuickSearch", "LoadIndexFailed", $"{IndexFilePath}: {ex.Message}", LogLevel.Error);
            return false;
        }
    }

    /// <summary>Xóa cache (RAM + file JSON) để lần tìm tiếp theo quét lại từ đầu — dùng cho nút "Làm mới index" trên UI.</summary>
    public static void InvalidateOwnIndex()
    {
        _ownIndex = null;
        try { if (File.Exists(IndexFilePath)) File.Delete(IndexFilePath); } catch { }
    }

    public static List<QuickSearchResult> SearchOwnIndex(string query)
    {
        var index = _ownIndex;
        if (index == null) return new List<QuickSearchResult>();
        return index
            .Where(r => r.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            .Take(MaxResults)
            .ToList();
    }

    /// <summary>Chờ job build/nạp index nền (nếu đang chạy) hoàn tất — gọi trước khi SearchOwnIndex nếu UI mở tab quá sớm.</summary>
    public static async Task WaitForIndexAsync()
    {
        if (_backgroundTask != null) await _backgroundTask;
    }
}
