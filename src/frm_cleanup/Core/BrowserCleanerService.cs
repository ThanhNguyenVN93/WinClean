using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public enum BrowserCleanCategory { Cache, Cookies, History, Autofill, Session }

public sealed class BrowserCleanItem
{
    public string BrowserName { get; init; } = "";
    public string ProfileName { get; init; } = "";
    public BrowserCleanCategory Category { get; init; }
    public string CategoryLabel { get; init; } = "";
    public List<string> Paths { get; init; } = new();
    public long SizeBytes { get; set; }
    public string[] ProcessNames { get; init; } = Array.Empty<string>();
}

public static class BrowserCleanerService
{
    private static readonly (string Name, string RelativeUserDataPath, string[] ProcessNames)[] ChromiumBrowsers =
    {
        ("Google Chrome", @"Google\Chrome\User Data", new[] { "chrome" }),
        ("Microsoft Edge", @"Microsoft\Edge\User Data", new[] { "msedge" }),
        ("Brave", @"BraveSoftware\Brave-Browser\User Data", new[] { "brave" }),
    };

    public static Task<List<BrowserCleanItem>> ScanAsync()
    {
        return Task.Run(() =>
        {
            var items = new List<BrowserCleanItem>();
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            foreach (var (name, relPath, procNames) in ChromiumBrowsers)
            {
                string userData = Path.Combine(localApp, relPath);
                if (!Directory.Exists(userData)) continue;

                var profileDirs = new List<string>();
                if (Directory.Exists(Path.Combine(userData, "Default"))) profileDirs.Add(Path.Combine(userData, "Default"));
                try
                {
                    profileDirs.AddRange(Directory.EnumerateDirectories(userData, "Profile *"));
                }
                catch { /* ignore */ }

                foreach (var profileDir in profileDirs)
                {
                    string profileName = Path.GetFileName(profileDir);
                    AddItem(items, name, profileName, BrowserCleanCategory.Cache, Strings.T("Bộ nhớ đệm (Cache)", "Cache"),
                        procNames, Path.Combine(profileDir, "Cache"), Path.Combine(profileDir, "Code Cache"), Path.Combine(profileDir, "GPUCache"));
                    AddItem(items, name, profileName, BrowserCleanCategory.Cookies, Strings.T("Cookie", "Cookies"),
                        procNames, Path.Combine(profileDir, @"Network\Cookies"), Path.Combine(profileDir, "Cookies"));
                    AddItem(items, name, profileName, BrowserCleanCategory.History, Strings.T("Lịch sử duyệt web", "Browsing History"),
                        procNames, Path.Combine(profileDir, "History"));
                    AddItem(items, name, profileName, BrowserCleanCategory.Autofill, Strings.T("Tự động điền (không gồm mật khẩu)", "Autofill (excludes saved passwords)"),
                        procNames, Path.Combine(profileDir, "Web Data"));
                    AddItem(items, name, profileName, BrowserCleanCategory.Session, Strings.T("Phiên làm việc / tab gần đây", "Session / recently closed tabs"),
                        procNames, Path.Combine(profileDir, "Sessions"), Path.Combine(profileDir, "Current Session"),
                        Path.Combine(profileDir, "Current Tabs"), Path.Combine(profileDir, "Last Session"), Path.Combine(profileDir, "Last Tabs"));
                }
            }

            // Firefox
            string ffProfilesRoot = Path.Combine(appData, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ffProfilesRoot))
            {
                string[] ffProc = { "firefox" };
                try
                {
                    foreach (var profileDir in Directory.EnumerateDirectories(ffProfilesRoot))
                    {
                        string profileName = Path.GetFileName(profileDir);
                        AddItem(items, "Mozilla Firefox", profileName, BrowserCleanCategory.Cache, Strings.T("Bộ nhớ đệm (Cache)", "Cache"),
                            ffProc, Path.Combine(profileDir, "cache2"), Path.Combine(profileDir, "startupCache"));
                        AddItem(items, "Mozilla Firefox", profileName, BrowserCleanCategory.Cookies, Strings.T("Cookie", "Cookies"),
                            ffProc, Path.Combine(profileDir, "cookies.sqlite"));
                        AddItem(items, "Mozilla Firefox", profileName, BrowserCleanCategory.Autofill, Strings.T("Dữ liệu biểu mẫu đã lưu", "Saved form data"),
                            ffProc, Path.Combine(profileDir, "formhistory.sqlite"));
                        AddItem(items, "Mozilla Firefox", profileName, BrowserCleanCategory.Session, Strings.T("Phiên làm việc / tab gần đây", "Session / recently closed tabs"),
                            ffProc, Path.Combine(profileDir, "sessionstore.jsonlz4"), Path.Combine(profileDir, "sessionstore-backups"));
                    }
                }
                catch { /* ignore */ }
            }

            return items.Where(i => i.SizeBytes > 0).OrderBy(i => i.BrowserName).ThenBy(i => i.ProfileName).ToList();
        });
    }

    private static void AddItem(List<BrowserCleanItem> items, string browserName, string profileName,
        BrowserCleanCategory category, string label, string[] processNames, params string[] paths)
    {
        long size = 0;
        foreach (var p in paths)
            size += GetPathSize(p);

        if (size <= 0) return;

        items.Add(new BrowserCleanItem
        {
            BrowserName = browserName,
            ProfileName = profileName,
            Category = category,
            CategoryLabel = label,
            Paths = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList(),
            SizeBytes = size,
            ProcessNames = processNames,
        });
    }

    private static long GetPathSize(string path)
    {
        try
        {
            if (File.Exists(path)) return new FileInfo(path).Length;
            if (Directory.Exists(path))
                return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(f =>
                {
                    try { return new FileInfo(f).Length; } catch { return 0L; }
                });
        }
        catch { /* ignore */ }
        return 0;
    }

    public static bool IsBrowserRunning(IEnumerable<string> processNames)
    {
        foreach (var name in processNames)
        {
            var procs = Process.GetProcessesByName(name);
            bool any = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            if (any) return true;
        }
        return false;
    }

    public static void CloseBrowser(IEnumerable<string> processNames)
    {
        foreach (var name in processNames)
        {
            foreach (var proc in Process.GetProcessesByName(name))
            {
                using (proc)
                {
                    try
                    {
                        proc.CloseMainWindow();
                        if (!proc.WaitForExit(3000))
                            proc.Kill();
                    }
                    catch { /* already exited or access denied */ }
                }
            }
        }
    }

    public static (long FreedBytes, int Failed) CleanItems(IEnumerable<BrowserCleanItem> items)
    {
        long freed = 0;
        int failed = 0;
        foreach (var item in items)
        {
            foreach (var path in item.Paths)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        long len = new FileInfo(path).Length;
                        File.Delete(path);
                        freed += len;
                    }
                    else if (Directory.Exists(path))
                    {
                        long dirLen = GetPathSize(path);
                        Directory.Delete(path, recursive: true);
                        freed += dirLen;
                    }
                }
                catch
                {
                    failed++;
                }
            }
        }
        return (freed, failed);
    }
}
