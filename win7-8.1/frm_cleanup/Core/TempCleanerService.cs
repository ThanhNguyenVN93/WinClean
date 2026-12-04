using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public enum TempGroup
{
    Windows,
    Browsers,
    Applications
}

public sealed class TempItem
{
    public string Id { get; init; } = "";
    public TempGroup Group { get; init; }
    public string Name { get; init; } = "";
    public string[] Paths { get; init; } = Array.Empty<string>();
    public string FilePattern { get; init; } = "*";
    public int MinAgeDays { get; init; } = 0;

    public int FoundFiles { get; set; }
    public long FoundBytes { get; set; }
    public List<string> PreviewFiles { get; } = new();
    public bool IsSelected { get; set; } = true;

    public bool IsAvailable => Paths.Any(p => !string.IsNullOrWhiteSpace(p) && (Directory.Exists(p) || File.Exists(p)));
}

public static class TempCleanerService
{
    public static List<TempItem> GetAllItems()
    {
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string commonApp = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string temp = Path.GetTempPath();

        static string[] ValidPaths(params (string root, string rel)[] candidates) =>
            candidates
                .Where(c => !string.IsNullOrWhiteSpace(c.root))
                .Select(c => string.IsNullOrEmpty(c.rel) ? c.root : Path.Combine(c.root, c.rel))
                .ToArray();

        int tempMinAgeDays = AppDataService.LoadSettings().DeleteWindowsTempOlderThan24h ? 1 : 0;

        var list = new List<TempItem>
        {
            // Windows
            new() { Id = "tmp_sys", Group = TempGroup.Windows, Name = "System Temporary Files", Paths = ValidPaths((winDir, "Temp")), MinAgeDays = tempMinAgeDays },
            new() { Id = "tmp_usr", Group = TempGroup.Windows, Name = "User Temporary Files", Paths = ValidPaths((temp, "")), MinAgeDays = tempMinAgeDays },
            new() { Id = "tmp_thumb", Group = TempGroup.Windows, Name = "Thumbnail Cache", Paths = ValidPaths((localApp, @"Microsoft\Windows\Explorer")), FilePattern = "thumbcache_*.db" },
            new() { Id = "tmp_dump", Group = TempGroup.Windows, Name = "Memory Dump Files", Paths = ValidPaths((winDir, "Minidump"), (winDir, "memory.dmp")) },
            new() { Id = "tmp_wer", Group = TempGroup.Windows, Name = "Windows Error Reports", Paths = ValidPaths((localApp, @"Microsoft\Windows\WER"), (commonApp, @"Microsoft\Windows\WER")) },
            new() { Id = "tmp_logs", Group = TempGroup.Windows, Name = "System Log Files", Paths = ValidPaths((winDir, "Logs")) },
            new() { Id = "tmp_rdp", Group = TempGroup.Windows, Name = "Remote Desktop Cache", Paths = ValidPaths((localApp, @"Microsoft\Terminal Server Client\Cache")) },
            new() { Id = "tmp_prefetch", Group = TempGroup.Windows, Name = "Old Prefetch Data (>30 days)", Paths = ValidPaths((winDir, "Prefetch")), FilePattern = "*.pf", MinAgeDays = 30 },
            new() { Id = "tmp_wu", Group = TempGroup.Windows, Name = "Windows Update Download Cache", Paths = ValidPaths((winDir, @"SoftwareDistribution\Download")) },

            // Browsers (Cache only)
            new() { Id = "tmp_chrome", Group = TempGroup.Browsers, Name = "Google Chrome Cache", Paths = ValidPaths((localApp, @"Google\Chrome\User Data\Default\Cache")) },
            new() { Id = "tmp_edge", Group = TempGroup.Browsers, Name = "Microsoft Edge Cache", Paths = ValidPaths((localApp, @"Microsoft\Edge\User Data\Default\Cache")) },
            new() { Id = "tmp_coccoc", Group = TempGroup.Browsers, Name = "Coc Coc Cache", Paths = ValidPaths((localApp, @"CocCoc\Browser\User Data\Default\Cache")) },
            new() { Id = "tmp_brave", Group = TempGroup.Browsers, Name = "Brave Cache", Paths = ValidPaths((localApp, @"BraveSoftware\Brave-Browser\User Data\Default\Cache")) },
            new() { Id = "tmp_opera", Group = TempGroup.Browsers, Name = "Opera Cache", Paths = ValidPaths((appData, @"Opera Software\Opera Stable\Cache")) },
            new() { Id = "tmp_vivaldi", Group = TempGroup.Browsers, Name = "Vivaldi Cache", Paths = ValidPaths((localApp, @"Vivaldi\User Data\Default\Cache")) },

            // Applications
            new() { Id = "app_onedrive", Group = TempGroup.Applications, Name = "MS OneDrive Logs", Paths = ValidPaths((localApp, @"Microsoft\OneDrive\logs"), (localApp, @"Microsoft\OneDrive\setup\logs")) },
            new() { Id = "app_steam", Group = TempGroup.Applications, Name = "Steam HTML Cache", Paths = ValidPaths((localApp, @"Steam\htmlcache")) },
            new() { Id = "app_vlc", Group = TempGroup.Applications, Name = "VLC Media Player Cache", Paths = ValidPaths((appData, @"vlc\art")) },
            new() { Id = "app_qbit", Group = TempGroup.Applications, Name = "qBittorrent Temp", Paths = ValidPaths((localApp, @"qBittorrent\logs")) },
            new() { Id = "app_idm", Group = TempGroup.Applications, Name = "Internet Download Manager Temp", Paths = ValidPaths((appData, @"IDMan\DwnlData")) },
        };

        return list.Where(i => i.IsAvailable).ToList();
    }

    public static Task ScanAsync(List<TempItem> items, CancellationToken ct = default)
    {
        var snapshot = items.ToList();

        return Task.Run(() =>
        {
            DateTime cutoffUtc = DateTime.UtcNow;
            foreach (var item in snapshot)
            {
                ct.ThrowIfCancellationRequested();
                int count = 0;
                long bytes = 0;
                item.PreviewFiles.Clear();

                foreach (var p in item.Paths)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(p)) continue;

                    if (File.Exists(p))
                    {
                        if (TryMeasureMatchingFile(p, item.MinAgeDays, cutoffUtc, out long len))
                        {
                            count++;
                            bytes += len;
                            if (item.PreviewFiles.Count < 100) item.PreviewFiles.Add(p);
                        }
                    }
                    else if (Directory.Exists(p))
                    {
                        foreach (var f in AppDataService.SafeEnumerateFiles(p, item.FilePattern, ct))
                        {
                            if (TryMeasureMatchingFile(f, item.MinAgeDays, cutoffUtc, out long len))
                            {
                                count++;
                                bytes += len;
                                if (item.PreviewFiles.Count < 100) item.PreviewFiles.Add(f);
                            }
                        }
                    }
                }

                item.FoundFiles = count;
                item.FoundBytes = bytes;
            }
        }, ct);
    }

    public static Task<(int DeletedFiles, long FreedBytes, int SkippedFiles)> CleanAsync(
        IEnumerable<TempItem> selectedItems,
        CancellationToken ct = default)
    {
        var snapshot = selectedItems.Where(i => i.IsSelected).ToList();

        return Task.Run(() =>
        {
            int deleted = 0;
            int skipped = 0;
            long freed = 0;
            DateTime cutoffUtc = DateTime.UtcNow;

            foreach (var item in snapshot)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var p in item.Paths)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(p)) continue;

                    if (File.Exists(p))
                    {
                        if (TryDeleteMatchingFile(p, item.MinAgeDays, cutoffUtc, out long len, out bool wasSkipped))
                        {
                            deleted++;
                            freed += len;
                        }
                        else if (wasSkipped) skipped++;
                    }
                    else if (Directory.Exists(p))
                    {
                        foreach (var f in AppDataService.SafeEnumerateFiles(p, item.FilePattern, ct))
                        {
                            if (TryDeleteMatchingFile(f, item.MinAgeDays, cutoffUtc, out long len, out bool wasSkipped))
                            {
                                deleted++;
                                freed += len;
                            }
                            else if (wasSkipped) skipped++;
                        }
                    }
                }
            }

            return (deleted, freed, skipped);
        }, ct);
    }

    private static bool TryMeasureMatchingFile(string path, int minAgeDays, DateTime cutoffUtc, out long length)
    {
        length = 0;
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || (fi.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;

            if (minAgeDays > 0 && (cutoffUtc - fi.LastWriteTimeUtc).TotalDays < minAgeDays)
                return false;

            length = fi.Length;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryDeleteMatchingFile(string path, int minAgeDays, DateTime cutoffUtc, out long length, out bool wasSkipped)
    {
        length = 0;
        wasSkipped = false;
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || (fi.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;

            if (minAgeDays > 0 && (cutoffUtc - fi.LastWriteTimeUtc).TotalDays < minAgeDays)
                return false;

            long len = fi.Length;
            File.Delete(path);
            length = len;
            return true;
        }
        catch
        {
            wasSkipped = true;
            return false;
        }
    }
}
