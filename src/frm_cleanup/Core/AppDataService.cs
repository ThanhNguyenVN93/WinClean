using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace frm_cleanup.Core;

public enum LogLevel { Info, Warning, Error }

public sealed class IgnoreEntry
{
    public string Key { get; set; } = "";
    public string AddedDate { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public string Reason { get; set; } = "user";
}

public sealed class AppSettings
{
    public string Language { get; set; } = "vi"; // vi, en
    public bool IsDarkMode { get; set; } = false;
    public bool RunAtStartup { get; set; } = false;
    public bool StartMinimizedOnBoot { get; set; } = true;
    public bool MinimizeToTray { get; set; } = false;
    public bool DeleteWindowsTempOlderThan24h { get; set; } = true;
    public bool EraseTracksOnLogoff { get; set; } = false;

    public bool CreateLogsOnChange { get; set; } = true;
    public int MaxLogFiles { get; set; } = 5;

    public int BackupRetentionDays { get; set; } = 7; // 0 = Never, 1 = 1 day, 7 = 1 week, 30 = 1 month
    public int MaxBackups { get; set; } = 5;
    public bool ProtectRegistry { get; set; } = true;
    public bool ProtectTracks { get; set; } = true;
    public bool ProtectTemp { get; set; } = true;

    public string UserScope { get; set; } = "CurrentUser"; // CurrentUser, AllUsers, SelectedUsers
    public List<string> SelectedUsers { get; set; } = new();

    public bool GameBoosterEnabled { get; set; } = false;

    public bool AutoCleanEnabled { get; set; } = false;
    public int AutoCleanIntervalDays { get; set; } = 7;
    public int AutoCleanHour { get; set; } = 3;
    public DateTime? AutoCleanLastRunUtc { get; set; } = null;

    public bool ClipboardHistoryEnabled { get; set; } = true;

    public static AppSettings Recommended() => new();
}

public static class AppDataService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly object IoLock = new();

    public static string AppDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "frm_cleanup");

    public static string IgnoreFilePath => Path.Combine(AppDir, "ignore_registry.json");
    public static string SettingsFilePath => Path.Combine(AppDir, "settings.json");
    public static string LogsDir => Path.Combine(AppDir, "Logs");

    public static AppSettings LoadSettings()
    {
        lock (IoLock)
        {
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    var json = File.ReadAllText(SettingsFilePath);
                    return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                }
            }
            catch { }
            return new AppSettings();
        }
    }

    public static void SaveSettings(AppSettings settings)
    {
        lock (IoLock)
        {
            WriteTextAtomic(SettingsFilePath, JsonSerializer.Serialize(settings, JsonOpts));
        }
    }

    public static List<IgnoreEntry> LoadIgnoreList()
    {
        lock (IoLock)
        {
            try
            {
                if (File.Exists(IgnoreFilePath))
                {
                    var json = File.ReadAllText(IgnoreFilePath);
                    var items = JsonSerializer.Deserialize<List<IgnoreEntry>>(json) ?? new List<IgnoreEntry>();
                    return items.Where(i => i is not null && !string.IsNullOrWhiteSpace(i.Key)).ToList();
                }
            }
            catch { }
            return new List<IgnoreEntry>();
        }
    }

    public static void SaveIgnoreList(List<IgnoreEntry> entries)
    {
        lock (IoLock)
        {
            var sanitized = entries
                .Where(i => i is not null && !string.IsNullOrWhiteSpace(i.Key))
                .ToList();
            WriteTextAtomic(IgnoreFilePath, JsonSerializer.Serialize(sanitized, JsonOpts));
        }
    }

    private static string SanitizeLogFolderName(string module)
    {
        if (string.IsNullOrWhiteSpace(module)) return "General";
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(module.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "General" : cleaned;
    }

    public static void WriteLog(string module, string action, string details, LogLevel level = LogLevel.Info)
    {
        lock (IoLock)
        {
            try
            {
                var settings = LoadSettings();
                if (!settings.CreateLogsOnChange) return;

                string safeModule = SanitizeLogFolderName(module);
                string featureDir = Path.Combine(LogsDir, safeModule);
                Directory.CreateDirectory(featureDir);
                string fileName = $"{safeModule}_{DateTime.Now:yyyy-MM-dd}.log";
                string path = Path.Combine(featureDir, fileName);
                string levelTag = level switch { LogLevel.Warning => "WARN", LogLevel.Error => "ERROR", _ => "INFO" };
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{levelTag}] [{module}] {action}: {details}{Environment.NewLine}";
                File.AppendAllText(path, line);

                EnforceMaxLogs(settings.MaxLogFiles);
            }
            catch
            {
                // Logging failure should not crash cleaning operations
            }
        }
    }

    public static void EnforceMaxLogs(int maxFiles)
    {
        if (maxFiles <= 0) return;

        lock (IoLock)
        {
            try
            {
                if (!Directory.Exists(LogsDir)) return;
                var root = new DirectoryInfo(LogsDir);
                foreach (var dir in root.GetDirectories().Append(root))
                {
                    var files = dir.GetFiles("*.log")
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .Skip(maxFiles)
                        .ToList();
                    foreach (var f in files)
                    {
                        try { f.Delete(); } catch { }
                    }
                }
            }
            catch { }
        }
    }

    public static void EnforceBackupPolicy(string backupDir)
    {
        var settings = LoadSettings();
        lock (IoLock)
        {
            try
            {
                if (!Directory.Exists(backupDir)) return;
                var files = new DirectoryInfo(backupDir)
                    .GetFiles("*.reg")
                    .OrderByDescending(f => f.CreationTimeUtc)
                    .ToList();

                if (settings.BackupRetentionDays > 0)
                {
                    DateTime cutoff = DateTime.UtcNow.AddDays(-settings.BackupRetentionDays);
                    foreach (var f in files.Where(f => f.CreationTimeUtc < cutoff).ToList())
                    {
                        try { f.Delete(); files.Remove(f); } catch { }
                    }
                }

                if (settings.MaxBackups > 0)
                {
                    foreach (var f in files.Skip(settings.MaxBackups))
                    {
                        try { f.Delete(); } catch { }
                    }
                }
            }
            catch { }
        }
    }

    public static List<string> GetLocalUserProfiles()
    {
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Default", "Default User", "Public", "All Users", "WsiAccount", "DefaultAccount"
        };

        try
        {
            string usersRoot = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? @"C:\Users";
            if (!Directory.Exists(usersRoot)) return new List<string> { Environment.UserName };

            return Directory.GetDirectories(usersRoot)
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name) && !excluded.Contains(name))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList()!;
        }
        catch
        {
            return new List<string> { Environment.UserName };
        }
    }

    private static void WriteTextAtomic(string targetPath, string content)
    {
        string dir = Path.GetDirectoryName(targetPath) ?? AppDir;
        Directory.CreateDirectory(dir);
        string tempPath = Path.Combine(dir, $"{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tempPath, content);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch { }
        }
    }

    /// <summary>
    /// Recursively enumerates files under <paramref name="rootDir"/> while skipping symlinks/junctions
    /// (ReparsePoints) and catching per-directory access errors so one locked folder does not abort the scan.
    /// </summary>
    internal static IEnumerable<string> SafeEnumerateFiles(
        string rootDir,
        string pattern = "*",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
            yield break;

        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string current = stack.Pop();

            DirectoryInfo di;
            try
            {
                di = new DirectoryInfo(current);
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                    continue;
            }
            catch
            {
                continue;
            }

            IEnumerable<FileInfo> files;
            try
            {
                files = di.EnumerateFiles(pattern, SearchOption.TopDirectoryOnly);
            }
            catch
            {
                files = Array.Empty<FileInfo>();
            }

            foreach (var fi in files)
            {
                ct.ThrowIfCancellationRequested();
                bool isReparse;
                try
                {
                    isReparse = (fi.Attributes & FileAttributes.ReparsePoint) != 0;
                }
                catch
                {
                    continue;
                }

                if (!isReparse)
                    yield return fi.FullName;
            }

            IEnumerable<DirectoryInfo> subDirs;
            try
            {
                subDirs = di.EnumerateDirectories("*", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                continue;
            }

            foreach (var sub in subDirs)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) == 0)
                        stack.Push(sub.FullName);
                }
                catch { }
            }
        }
    }
}
