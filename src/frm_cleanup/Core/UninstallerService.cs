using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class InstalledAppInfo
{
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string Publisher { get; init; } = "";
    public DateTime? InstallDate { get; init; }
    public long EstimatedSizeKb { get; init; }
    public string UninstallString { get; init; } = "";
    public string QuietUninstallString { get; init; } = "";
    public string InstallLocation { get; init; } = "";
    public string RegistryKeyPath { get; init; } = "";
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
}

public sealed class LeftoverItem
{
    public string Path { get; init; } = "";
    public bool IsRegistry { get; init; }
    public bool IsFile { get; init; }
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
}

public static class UninstallerService
{
    private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool MoveFileEx(string lpExistingFileName, string? lpNewFileName, uint dwFlags);

    private const uint MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

    // --- Restart Manager: tìm và đóng tiến trình đang khóa file, giống cách LockHunter/IObit Unlocker hoạt động ---
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames,
        uint nApplications, IntPtr rgApplications, uint nServices, string[] rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps, out uint lpdwRebootReasons);

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "csrss", "wininit", "winlogon", "smss", "services", "lsass", "explorer",
    };

    /// <summary>Tìm các tiến trình đang giữ file, đóng chúng, rồi thử xóa lại ngay (không cần công cụ bên thứ 3).</summary>
    private static bool TryUnlockAndDelete(string filePath)
    {
        if (!File.Exists(filePath)) return true;

        try
        {
            if (RmStartSession(out uint session, 0, Guid.NewGuid().ToString("N")[..20]) != 0)
                return false;

            try
            {
                var files = new[] { filePath };
                if (RmRegisterResources(session, 1, files, 0, IntPtr.Zero, 0, Array.Empty<string>()) != 0)
                    return false;

                uint pnProcInfo = 0;
                RmGetList(session, out uint needed, ref pnProcInfo, null, out _);
                if (needed == 0) return false;

                var infos = new RM_PROCESS_INFO[needed];
                pnProcInfo = needed;
                if (RmGetList(session, out _, ref pnProcInfo, infos, out _) != 0)
                    return false;

                int currentPid = Environment.ProcessId;
                for (int i = 0; i < pnProcInfo; i++)
                {
                    int pid = infos[i].Process.dwProcessId;
                    if (pid == currentPid) continue;
                    try
                    {
                        using var proc = Process.GetProcessById(pid);
                        if (ProtectedProcessNames.Contains(proc.ProcessName)) continue;
                        proc.Kill();
                        proc.WaitForExit(3000);
                    }
                    catch
                    {
                        // process already gone, or access denied — ignore and try deleting anyway
                    }
                }
            }
            finally
            {
                RmEndSession(session);
            }

            try
            {
                File.Delete(filePath);
                return true;
            }
            catch
            {
                return false;
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Thử xóa thư mục; nếu có file bị khóa thì tự tìm-và-đóng tiến trình khóa rồi thử lại, không cần công cụ bên thứ 3.</summary>
    private static bool TryForceDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch
        {
            // fall through to per-file unlock
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { File.Delete(file); }
                catch { TryUnlockAndDelete(file); }
            }
        }
        catch
        {
            // directory enumeration itself failed — fall through to the final delete attempt below
        }

        try
        {
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static Task<List<InstalledAppInfo>> GetInstalledAppsAsync()
    {
        return Task.Run(() =>
        {
            var results = new List<InstalledAppInfo>();
            var scans = new (RegistryHive Hive, RegistryView View)[]
            {
                (RegistryHive.LocalMachine, RegistryView.Registry64),
                (RegistryHive.LocalMachine, RegistryView.Registry32),
                (RegistryHive.CurrentUser, RegistryView.Registry64),
            };

            foreach (var (hive, view) in scans)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var uninstallKey = baseKey.OpenSubKey(UninstallKeyPath);
                    if (uninstallKey is null) continue;

                    foreach (var subName in uninstallKey.GetSubKeyNames())
                    {
                        using var sub = uninstallKey.OpenSubKey(subName);
                        if (sub is null) continue;

                        string name = sub.GetValue("DisplayName") as string ?? "";
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        if ((sub.GetValue("SystemComponent") as int?) == 1) continue;
                        if (sub.GetValue("ParentKeyName") != null) continue; // hide update entries

                        DateTime? installDate = null;
                        if (sub.GetValue("InstallDate") is string ds && ds.Length == 8 &&
                            DateTime.TryParseExact(ds, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt))
                            installDate = dt;

                        results.Add(new InstalledAppInfo
                        {
                            Name = name,
                            Version = sub.GetValue("DisplayVersion") as string ?? "",
                            Publisher = sub.GetValue("Publisher") as string ?? "",
                            InstallDate = installDate,
                            EstimatedSizeKb = Convert.ToInt64(sub.GetValue("EstimatedSize") ?? 0L),
                            UninstallString = sub.GetValue("UninstallString") as string ?? "",
                            QuietUninstallString = sub.GetValue("QuietUninstallString") as string ?? "",
                            InstallLocation = sub.GetValue("InstallLocation") as string ?? "",
                            RegistryKeyPath = $@"{UninstallKeyPath}\{subName}",
                            Hive = hive,
                            View = view,
                        });
                    }
                }
                catch
                {
                    // skip inaccessible hive/view
                }
            }

            return results
                .GroupBy(a => (a.Name, a.Version))
                .Select(g => g.First())
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        });
    }

    public static bool LaunchUninstaller(InstalledAppInfo app)
    {
        string cmd = !string.IsNullOrWhiteSpace(app.QuietUninstallString) ? app.QuietUninstallString : app.UninstallString;
        if (string.IsNullOrWhiteSpace(cmd)) return false;

        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c {cmd}") { UseShellExecute = true };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ForceRemove(InstalledAppInfo app, bool deleteInstallFolder)
    {
        bool ok = true;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(app.Hive, app.View);
            baseKey.DeleteSubKeyTree(app.RegistryKeyPath, throwOnMissingSubKey: false);
        }
        catch
        {
            ok = false;
        }

        if (deleteInstallFolder && !string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation))
        {
            try
            {
                Directory.Delete(app.InstallLocation, recursive: true);
                RemoveEmptyParentFolders(app.InstallLocation);
            }
            catch
            {
                ok = false;
            }
        }

        return ok;
    }

    /// <summary>Sau khi xóa thư mục cài đặt, dọn luôn các thư mục cha (vd thư mục theo tên nhà phát hành như
    /// "Program Files\VS Revo Group") nếu chúng rỗng - nhưng không bao giờ đụng tới Program Files/ProgramData gốc.</summary>
    private static void RemoveEmptyParentFolders(string deletedPath)
    {
        var protectedRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };

        string normalized = deletedPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? parent = Path.GetDirectoryName(normalized);
        while (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
        {
            if (protectedRoots.Any(r => string.Equals(r, parent, StringComparison.OrdinalIgnoreCase)))
                break;

            try
            {
                if (Directory.EnumerateFileSystemEntries(parent).Any())
                    break;
                Directory.Delete(parent);
            }
            catch
            {
                break;
            }

            parent = Path.GetDirectoryName(parent);
        }
    }

    public static Task<List<LeftoverItem>> ScanLeftoversAsync(string appName)
    {
        return Task.Run(() =>
        {
            var items = new List<LeftoverItem>();
            if (string.IsNullOrWhiteSpace(appName) || appName.Length < 3) return items;

            // Leftover folders in common install/data roots (machine-wide)
            var roots = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            };

            // Quét cho tất cả user (giống Revo "All Users"), không chỉ user hiện tại
            string usersRoot = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? @"C:\Users";
            try
            {
                foreach (var userDir in Directory.EnumerateDirectories(usersRoot))
                {
                    roots.Add(Path.Combine(userDir, "AppData", "Local"));
                    roots.Add(Path.Combine(userDir, "AppData", "Roaming"));
                }
            }
            catch
            {
                // fall back to current user only if we can't enumerate other profiles
                roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            }

            foreach (var root in roots.Distinct())
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                try
                {
                    foreach (var dir in Directory.EnumerateDirectories(root))
                    {
                        var dirName = Path.GetFileName(dir);
                        if (dirName.Contains(appName, StringComparison.OrdinalIgnoreCase))
                            items.Add(new LeftoverItem { Path = dir });
                    }
                }
                catch
                {
                    // skip inaccessible root
                }
            }

            // Shortcut (.lnk) rác ở Start Menu / Desktop - quét thêm 1 cấp con vì shortcut thường nằm
            // trong thư mục con theo tên nhà phát hành (vd Start Menu\Programs\VS Revo Group\Revo Uninstaller Pro.lnk).
            string commonStartMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
            string userStartMenu = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
            var shortcutRoots = new List<string>
            {
                string.IsNullOrWhiteSpace(commonStartMenu) ? "" : Path.Combine(commonStartMenu, "Programs"),
                string.IsNullOrWhiteSpace(userStartMenu) ? "" : Path.Combine(userStartMenu, "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            };

            var matchedShortcutDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void ScanShortcutFolder(string folder)
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
                try
                {
                    foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
                    {
                        bool isDir = Directory.Exists(entry);
                        bool isLnk = !isDir && entry.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
                        if (!isDir && !isLnk) continue;
                        var name = isDir ? Path.GetFileName(entry) : Path.GetFileNameWithoutExtension(entry);
                        if (name.Contains(appName, StringComparison.OrdinalIgnoreCase))
                        {
                            items.Add(new LeftoverItem { Path = entry, IsFile = isLnk });
                            if (isDir) matchedShortcutDirs.Add(entry);
                        }
                    }
                }
                catch
                {
                    // skip inaccessible folder
                }
            }

            foreach (var shortcutRoot in shortcutRoots.Distinct())
            {
                ScanShortcutFolder(shortcutRoot);
                if (!Directory.Exists(shortcutRoot)) continue;
                try
                {
                    foreach (var subDir in Directory.EnumerateDirectories(shortcutRoot))
                    {
                        if (!matchedShortcutDirs.Contains(subDir))
                            ScanShortcutFolder(subDir);
                    }
                }
                catch
                {
                    // skip inaccessible folder
                }
            }

            // Leftover registry subkeys under HKCU/HKLM Software
            var regRoots = new (RegistryHive Hive, RegistryView View, string Path)[]
            {
                (RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE"),
                (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE"),
                (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE"),
            };

            foreach (var (hive, view, path) in regRoots)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var softwareKey = baseKey.OpenSubKey(path);
                    if (softwareKey is null) continue;

                    foreach (var subName in softwareKey.GetSubKeyNames())
                    {
                        if (subName.Contains(appName, StringComparison.OrdinalIgnoreCase))
                            items.Add(new LeftoverItem { Path = $@"{path}\{subName}", IsRegistry = true, Hive = hive, View = view });
                    }
                }
                catch
                {
                    // skip inaccessible hive/view
                }
            }

            return items;
        });
    }

    public static (int Deleted, int Scheduled, int Failed) DeleteLeftovers(IEnumerable<LeftoverItem> items)
    {
        int deleted = 0, scheduled = 0, failed = 0;
        foreach (var item in items)
        {
            if (item.IsRegistry)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(item.Hive, item.View);
                    baseKey.DeleteSubKeyTree(item.Path, throwOnMissingSubKey: false);
                    deleted++;
                }
                catch
                {
                    failed++;
                }
                continue;
            }

            if (item.IsFile)
            {
                try
                {
                    if (File.Exists(item.Path)) File.Delete(item.Path);
                    deleted++;
                }
                catch
                {
                    failed++;
                }
                continue;
            }

            if (!Directory.Exists(item.Path))
            {
                deleted++;
                continue;
            }

            // Bước 1: thử xóa trực tiếp, hoặc tự tìm và đóng tiến trình đang khóa file rồi xóa lại (built-in, không cần công cụ bên thứ 3).
            if (TryForceDeleteDirectory(item.Path))
            {
                deleted++;
                continue;
            }

            // Bước 2: nếu vẫn không xóa được (driver/antivirus khóa ở mức thấp, không có handle để đóng),
            // đặt lịch xóa khi khởi động lại máy (MOVEFILE_DELAY_UNTIL_REBOOT).
            if (ScheduleDirectoryDeleteOnReboot(item.Path))
                scheduled++;
            else
                failed++;
        }
        return (deleted, scheduled, failed);
    }

    /// <summary>Đánh dấu toàn bộ file/thư mục con để Windows tự xóa khi khởi động lại (MOVEFILE_DELAY_UNTIL_REBOOT).
    /// File cần xóa trước (bottom-up) để thư mục rỗng khi tới lượt bị xóa.</summary>
    private static bool ScheduleDirectoryDeleteOnReboot(string path)
    {
        bool anyScheduled = false;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                anyScheduled |= MoveFileEx(file, null, MOVEFILE_DELAY_UNTIL_REBOOT);

            var dirs = Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories)
                .OrderByDescending(d => d.Length); // leaf directories first
            foreach (var dir in dirs)
                anyScheduled |= MoveFileEx(dir, null, MOVEFILE_DELAY_UNTIL_REBOOT);

            anyScheduled |= MoveFileEx(path, null, MOVEFILE_DELAY_UNTIL_REBOOT);
        }
        catch
        {
            return anyScheduled;
        }
        return anyScheduled;
    }
}
