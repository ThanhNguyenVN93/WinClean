using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public enum TrackGroup
{
    Windows,
    Browsers,
    Plugins
}

public sealed class TrackItem
{
    public string Id { get; init; } = "";
    public TrackGroup Group { get; init; }
    public string? SubGroup { get; init; }
    public string Name { get; init; } = "";
    public string[] Paths { get; init; } = Array.Empty<string>();
    public string[] RegistryKeys { get; init; } = Array.Empty<string>();
    public bool IsSpecialClipboard { get; init; }
    public bool IsSpecialRecycleBin { get; init; }
    public bool BackupSqlite { get; init; }
    public string? IniSectionToClear { get; init; }

    public int FoundItems { get; set; }
    public long FoundBytes { get; set; }
    public List<string> PreviewFiles { get; } = new();
    public bool IsSelected { get; set; } = true;
    public bool DefaultSelected { get; init; } = true;

    public bool IsAvailable
    {
        get
        {
            if (IsSpecialClipboard || IsSpecialRecycleBin) return true;
            if (Paths.Any(p => !string.IsNullOrWhiteSpace(p) && (Directory.Exists(p) || File.Exists(p)))) return true;
            if (RegistryKeys.Any(RegistryKeyExists)) return true;
            return false;
        }
    }

    private static bool RegistryKeyExists(string fullPath)
    {
        try
        {
            if (!TracksEraserService.TryParseRegistryPath(fullPath, out var hive, out var sub))
                return false;

            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var k = baseKey.OpenSubKey(sub, false);
            return k != null;
        }
        catch
        {
            return false;
        }
    }
}

public static class TracksEraserService
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    private const uint SHERB_NOCONFIRMATION = 0x00000001;
    private const uint SHERB_NOPROGRESSUI = 0x00000002;
    private const uint SHERB_NOSOUND = 0x00000004;

    public static List<TrackItem> GetAllItems()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string temp = Path.GetTempPath();
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        static string[] ValidPaths(params (string root, string rel)[] candidates) =>
            candidates
                .Where(c => !string.IsNullOrWhiteSpace(c.root))
                .Select(c => string.IsNullOrEmpty(c.rel) ? c.root : Path.Combine(c.root, c.rel))
                .ToArray();

        var list = new List<TrackItem>
        {
            // Windows
            new() { Id = "win_recent", Group = TrackGroup.Windows, Name = "Windows Recent Documents", Paths = ValidPaths((appData, @"Microsoft\Windows\Recent")) },
            new() { Id = "win_jumplist", Group = TrackGroup.Windows, Name = "Quick Access / Jump List", Paths = ValidPaths((appData, @"Microsoft\Windows\Recent\AutomaticDestinations"), (appData, @"Microsoft\Windows\Recent\CustomDestinations")) },
            new() { Id = "win_runmru", Group = TrackGroup.Windows, Name = "Windows Start Menu Run", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\RunMRU" } },
            new() { Id = "win_comdlg", Group = TrackGroup.Windows, Name = "Common Dialog File/Folder Lists", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32" } },
            new() { Id = "win_search", Group = TrackGroup.Windows, Name = "Start Menu Search (WordWheelQuery)", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\WordWheelQuery" } },
            new() { Id = "win_clipboard", Group = TrackGroup.Windows, Name = "Windows Clipboard", IsSpecialClipboard = true },
            new() { Id = "win_temp", Group = TrackGroup.Windows, Name = "Windows Temporary Files", Paths = ValidPaths((temp, ""), (winDir, "Temp")) },
            new() { Id = "win_recycle", Group = TrackGroup.Windows, Name = "Windows Recycle Bin", IsSpecialRecycleBin = true },
            new() { Id = "win_userassist", Group = TrackGroup.Windows, Name = "Start Menu Click History (UserAssist)", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\UserAssist" } },
            new() { Id = "win_netplaces", Group = TrackGroup.Windows, Name = "My Network Places", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ComputerDescriptions" } },
            new() { Id = "win_gameux", Group = TrackGroup.Windows, Name = "Game Explorer", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\GameUX" } },
        };

        // Chromium Browsers
        var chromiumBrowsers = new (string Name, string ProfilePath)[]
        {
            ("Google Chrome", string.IsNullOrWhiteSpace(localApp) ? "" : Path.Combine(localApp, @"Google\Chrome\User Data\Default")),
            ("Microsoft Edge", string.IsNullOrWhiteSpace(localApp) ? "" : Path.Combine(localApp, @"Microsoft\Edge\User Data\Default")),
            ("Coc Coc", string.IsNullOrWhiteSpace(localApp) ? "" : Path.Combine(localApp, @"CocCoc\Browser\User Data\Default")),
            ("Brave", string.IsNullOrWhiteSpace(localApp) ? "" : Path.Combine(localApp, @"BraveSoftware\Brave-Browser\User Data\Default")),
            ("Opera", string.IsNullOrWhiteSpace(appData) ? "" : Path.Combine(appData, @"Opera Software\Opera Stable")),
            ("Vivaldi", string.IsNullOrWhiteSpace(localApp) ? "" : Path.Combine(localApp, @"Vivaldi\User Data\Default")),
            ("Yandex Browser", string.IsNullOrWhiteSpace(localApp) ? "" : Path.Combine(localApp, @"Yandex\YandexBrowser\User Data\Default")),
            ("Chromium", string.IsNullOrWhiteSpace(localApp) ? "" : Path.Combine(localApp, @"Chromium\User Data\Default")),
        };

        foreach (var (name, profile) in chromiumBrowsers)
        {
            if (string.IsNullOrWhiteSpace(profile) || !Directory.Exists(profile)) continue;
            string idPrefix = $"br_{name.ToLowerInvariant().Replace(' ', '_')}";
            list.AddRange(new TrackItem[]
            {
                new() { Id = $"{idPrefix}_history", Group = TrackGroup.Browsers, SubGroup = name, Name = "History", BackupSqlite = true, Paths = new[] { Path.Combine(profile, "History") } },
                new() { Id = $"{idPrefix}_cookies", Group = TrackGroup.Browsers, SubGroup = name, Name = "Cookies", BackupSqlite = true, IsSelected = false, DefaultSelected = false, Paths = new[] { Path.Combine(profile, @"Network\Cookies") } },
                new() { Id = $"{idPrefix}_cache", Group = TrackGroup.Browsers, SubGroup = name, Name = "Internet Cache", Paths = new[] { Path.Combine(profile, "Cache") } },
                new() { Id = $"{idPrefix}_forms", Group = TrackGroup.Browsers, SubGroup = name, Name = "Saved Form Information", BackupSqlite = true, IsSelected = false, DefaultSelected = false, Paths = new[] { Path.Combine(profile, "Web Data") } },
                new() { Id = $"{idPrefix}_session", Group = TrackGroup.Browsers, SubGroup = name, Name = "Session", Paths = new[] { Path.Combine(profile, "Sessions") } },
            });
        }

        // Firefox
        if (!string.IsNullOrWhiteSpace(appData))
        {
            string ffProfiles = Path.Combine(appData, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ffProfiles))
            {
                try
                {
                    var profileDirs = Directory.GetDirectories(ffProfiles);
                    if (profileDirs.Length > 0)
                    {
                        list.AddRange(new TrackItem[]
                        {
                            new() { Id = "br_ff_history", Group = TrackGroup.Browsers, SubGroup = "Mozilla Firefox", Name = "History", BackupSqlite = true, Paths = profileDirs.Select(d => Path.Combine(d, "places.sqlite")).ToArray() },
                            new() { Id = "br_ff_cookies", Group = TrackGroup.Browsers, SubGroup = "Mozilla Firefox", Name = "Cookies", BackupSqlite = true, IsSelected = false, DefaultSelected = false, Paths = profileDirs.Select(d => Path.Combine(d, "cookies.sqlite")).ToArray() },
                            new() { Id = "br_ff_cache", Group = TrackGroup.Browsers, SubGroup = "Mozilla Firefox", Name = "Internet Cache", Paths = profileDirs.Select(d => Path.Combine(d, "cache2")).ToArray() },
                            new() { Id = "br_ff_forms", Group = TrackGroup.Browsers, SubGroup = "Mozilla Firefox", Name = "Saved Form Information", BackupSqlite = true, IsSelected = false, DefaultSelected = false, Paths = profileDirs.Select(d => Path.Combine(d, "formhistory.sqlite")).ToArray() },
                            new() { Id = "br_ff_session", Group = TrackGroup.Browsers, SubGroup = "Mozilla Firefox", Name = "Session", Paths = profileDirs.Select(d => Path.Combine(d, "sessionstore.jsonlz4")).ToArray() },
                        });
                    }
                }
                catch { }
            }
        }

        // Plug-ins (MRU)
        list.AddRange(new TrackItem[]
        {
            new() { Id = "plg_mmc", Group = TrackGroup.Plugins, Name = "MS Management Console", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\MMC\Recent File List", @"HKCU\SOFTWARE\Microsoft\Microsoft Management Console\Recent File List" } },
            new() { Id = "plg_rdp", Group = TrackGroup.Plugins, Name = "Remote Desktop", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Terminal Server Client\Default", @"HKCU\SOFTWARE\Microsoft\Terminal Server Client\Servers" } },
            new() { Id = "plg_winrar", Group = TrackGroup.Plugins, Name = "WinRAR", RegistryKeys = new[] { @"HKCU\SOFTWARE\WinRAR\ArcHistory", @"HKCU\SOFTWARE\WinRAR\DialogEditHistory" } },
            new() { Id = "plg_7zip", Group = TrackGroup.Plugins, Name = "7-Zip", RegistryKeys = new[] { @"HKCU\SOFTWARE\7-Zip\FM" } },
            new() { Id = "plg_regedit", Group = TrackGroup.Plugins, Name = "RegEdit", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Applets\Regedit" } },
            new() { Id = "plg_mspaint", Group = TrackGroup.Plugins, Name = "MS Paint", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Applets\Paint\Recent File List" } },
            new() { Id = "plg_paintnet", Group = TrackGroup.Plugins, Name = "Paint.NET", RegistryKeys = new[] { @"HKCU\SOFTWARE\dotPDN LLC\Paint.NET\Recent File List" } },
            new() { Id = "plg_notepadpp", Group = TrackGroup.Plugins, Name = "Notepad++", Paths = ValidPaths((appData, @"Notepad++\session.xml")) },
            new() { Id = "plg_teamviewer", Group = TrackGroup.Plugins, Name = "TeamViewer", RegistryKeys = new[] { @"HKCU\SOFTWARE\TeamViewer\MRU" } },
            new() { Id = "plg_steam", Group = TrackGroup.Plugins, Name = "Steam", RegistryKeys = new[] { @"HKCU\SOFTWARE\Valve\Steam" } },
            new() { Id = "plg_vlc", Group = TrackGroup.Plugins, Name = "VLC Media Player", IniSectionToClear = "RecentsMRL", Paths = ValidPaths((appData, @"vlc\vlc-qt-interface.ini")) },
            new() { Id = "plg_wmp", Group = TrackGroup.Plugins, Name = "Windows Media Player", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\MediaPlayer\Player\RecentFileList", @"HKCU\SOFTWARE\Microsoft\MediaPlayer\Player\RecentURLList" } },
            new() { Id = "plg_formatfactory", Group = TrackGroup.Plugins, Name = "Format Factory", Paths = ValidPaths((appData, @"FreeTime\FormatFactory\history.xml")) },
            new() { Id = "plg_foxit", Group = TrackGroup.Plugins, Name = "Foxit PDF Editor", RegistryKeys = new[] { @"HKCU\SOFTWARE\Foxit Software\Foxit PDF Editor\Recent File List", @"HKCU\SOFTWARE\Foxit Software\Foxit PhantomPDF\Recent File List" } },
            new() { Id = "plg_adobe", Group = TrackGroup.Plugins, Name = "Adobe Acrobat / Reader", RegistryKeys = new[] { @"HKCU\SOFTWARE\Adobe\Acrobat Reader\DC\AVGeneral\cRecentFiles" } },
            new() { Id = "plg_idm", Group = TrackGroup.Plugins, Name = "Internet Download Manager", RegistryKeys = new[] { @"HKCU\SOFTWARE\DownloadManager\MRU" } },
            new() { Id = "plg_poweriso", Group = TrackGroup.Plugins, Name = "PowerISO", RegistryKeys = new[] { @"HKCU\SOFTWARE\PowerISO\Recent File List" } },
            new() { Id = "plg_office", Group = TrackGroup.Plugins, Name = "Microsoft Office (Word/Excel/PPT)", RegistryKeys = new[] { @"HKCU\SOFTWARE\Microsoft\Office\16.0\Common\OpenFind", @"HKCU\SOFTWARE\Microsoft\Office\16.0\Word\File MRU", @"HKCU\SOFTWARE\Microsoft\Office\16.0\Excel\File MRU", @"HKCU\SOFTWARE\Microsoft\Office\16.0\PowerPoint\File MRU" } },
            new() { Id = "plg_qbittorrent", Group = TrackGroup.Plugins, Name = "qBittorrent", Paths = ValidPaths((appData, @"qBittorrent\qBittorrent.ini")) },
            new() { Id = "plg_sumatra", Group = TrackGroup.Plugins, Name = "SumatraPDF", Paths = ValidPaths((appData, @"SumatraPDF\SumatraPDF.dat")) },
            new() { Id = "plg_vscode", Group = TrackGroup.Plugins, Name = "Visual Studio Code (Backups)", Paths = ValidPaths((appData, @"Code\Backups")) },
        });

        return list.Where(i => i.IsAvailable).ToList();
    }

    public static Task ScanAsync(List<TrackItem> items, CancellationToken ct = default)
    {
        var snapshot = items.ToList();

        return Task.Run(() =>
        {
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
                        if (TryGetFileLength(p, out long len))
                        {
                            count++;
                            bytes += len;
                            if (item.PreviewFiles.Count < 100) item.PreviewFiles.Add(p);
                        }
                    }
                    else if (Directory.Exists(p))
                    {
                        foreach (var f in AppDataService.SafeEnumerateFiles(p, "*", ct))
                        {
                            if (TryGetFileLength(f, out long len))
                            {
                                count++;
                                bytes += len;
                                if (item.PreviewFiles.Count < 100) item.PreviewFiles.Add(f);
                            }
                        }
                    }
                }

                foreach (var rk in item.RegistryKeys)
                {
                    ct.ThrowIfCancellationRequested();
                    int regCount = CountRegistryValues(rk);
                    count += regCount;
                    if (regCount > 0 && item.PreviewFiles.Count < 100) item.PreviewFiles.Add(rk);
                }

                if (item.IsSpecialClipboard || item.IsSpecialRecycleBin)
                    count = Math.Max(count, 1);

                item.FoundItems = count;
                item.FoundBytes = bytes;
            }
        }, ct);
    }

    public static Task<(int CleanedItems, long FreedBytes)> CleanAsync(
        IEnumerable<TrackItem> selectedItems,
        CancellationToken ct = default)
    {
        var snapshot = selectedItems.Where(i => i.IsSelected).ToList();

        return Task.Run(() =>
        {
            int cleaned = 0;
            long freed = 0;

            foreach (var item in snapshot)
            {
                ct.ThrowIfCancellationRequested();

                if (item.IsSpecialRecycleBin)
                {
                    if (EmptyRecycleBinOnSta())
                        cleaned++;
                    continue;
                }

                if (item.IsSpecialClipboard)
                {
                    if (TryClearClipboard())
                        cleaned++;
                    continue;
                }

                foreach (var p in item.Paths)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(p)) continue;

                    if (File.Exists(p))
                    {
                        if (!string.IsNullOrEmpty(item.IniSectionToClear))
                        {
                            if (TryClearIniSection(p, item.IniSectionToClear!))
                                cleaned++;
                        }
                        else if (TryCleanFile(p, item.BackupSqlite, out long len))
                        {
                            cleaned++;
                            freed += len;
                        }
                    }
                    else if (Directory.Exists(p))
                    {
                        foreach (var f in AppDataService.SafeEnumerateFiles(p, "*", ct))
                        {
                            if (TryCleanFile(f, backupSqlite: false, out long len))
                            {
                                cleaned++;
                                freed += len;
                            }
                        }
                    }
                }

                foreach (var rk in item.RegistryKeys)
                {
                    ct.ThrowIfCancellationRequested();
                    cleaned += ClearRegistryValues(rk);
                }
            }

            return (cleaned, freed);
        }, ct);
    }

    private static bool TryClearIniSection(string path, string sectionName)
    {
        try
        {
            var lines = File.ReadAllLines(path);
            var kept = new List<string>(lines.Length);
            bool inTargetSection = false;
            bool removedAny = false;
            string header = $"[{sectionName}]";

            foreach (var line in lines)
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    inTargetSection = string.Equals(trimmed, header, StringComparison.OrdinalIgnoreCase);
                    if (inTargetSection)
                    {
                        removedAny = true;
                        continue;
                    }
                }
                if (!inTargetSection)
                    kept.Add(line);
            }

            if (removedAny)
                File.WriteAllLines(path, kept);
            return removedAny;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetFileLength(string path, out long length)
    {
        length = 0;
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || (fi.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            length = fi.Length;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryCleanFile(string path, bool backupSqlite, out long length)
    {
        length = 0;
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || (fi.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;

            long len = fi.Length;

            if (backupSqlite)
            {
                // Verify exclusive access before creating backup so locked browser DBs do not leave stale .bak files
                using (var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                }
                File.Copy(path, path + ".bak", overwrite: true);
            }

            File.Delete(path);
            length = len;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool EmptyRecycleBinOnSta()
    {
        bool success = false;
        var thread = new Thread(() =>
        {
            try
            {
                int hr = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
                success = hr == 0;
            }
            catch
            {
                success = false;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return success;
    }

    private static bool TryClearClipboard()
    {
        if (!OpenClipboard(IntPtr.Zero))
            return false;

        try
        {
            return EmptyClipboard();
        }
        finally
        {
            CloseClipboard();
        }
    }

    internal static bool TryParseRegistryPath(string fullPath, out RegistryHive hive, out string subKeyPath)
    {
        hive = RegistryHive.CurrentUser;
        subKeyPath = "";

        int idx = fullPath.IndexOf('\\');
        if (idx <= 0 || idx >= fullPath.Length - 1) return false;

        string hiveName = fullPath[..idx].ToUpperInvariant();
        subKeyPath = fullPath[(idx + 1)..];

        switch (hiveName)
        {
            case "HKCU":
                hive = RegistryHive.CurrentUser;
                return true;
            case "HKLM":
                hive = RegistryHive.LocalMachine;
                return true;
            default:
                return false;
        }
    }

    private static int CountRegistryValues(string fullPath)
    {
        try
        {
            if (!TryParseRegistryPath(fullPath, out var hive, out var sub)) return 0;
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var k = baseKey.OpenSubKey(sub, false);
            return k == null ? 0 : CountValuesRecursive(k);
        }
        catch
        {
            return 0;
        }
    }

    private static int CountValuesRecursive(RegistryKey key)
    {
        int count = key.GetValueNames().Length;
        foreach (var subName in key.GetSubKeyNames())
        {
            try
            {
                using var sub = key.OpenSubKey(subName, false);
                if (sub != null) count += CountValuesRecursive(sub);
            }
            catch { }
        }
        return count;
    }

    private static int ClearRegistryValues(string fullPath)
    {
        try
        {
            if (!TryParseRegistryPath(fullPath, out var hive, out var sub)) return 0;
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var k = baseKey.OpenSubKey(sub, true);
            return k == null ? 0 : ClearValuesRecursive(k);
        }
        catch
        {
            return 0;
        }
    }

    private static int ClearValuesRecursive(RegistryKey key)
    {
        int count = 0;
        foreach (var v in key.GetValueNames())
        {
            try
            {
                key.DeleteValue(v, false);
                count++;
            }
            catch { }
        }
        foreach (var subName in key.GetSubKeyNames())
        {
            try
            {
                using var sub = key.OpenSubKey(subName, true);
                if (sub != null) count += ClearValuesRecursive(sub);
            }
            catch { }
        }
        return count;
    }
}
