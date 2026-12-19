using frm_cleanup.UI;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace frm_cleanup.Core;

public sealed class ContextMenuEntry
{
    public string Name { get; init; } = "";
    public string Scope { get; init; } = "";
    public string RegPath { get; init; } = "";
    public string Target { get; init; } = "";
    public bool IsHandler { get; init; }
    public bool IsSystem { get; init; }
    public string Source => IsSystem ? Strings.T("Hệ thống", "System") : Strings.T("Bên thứ 3", "Third-party");
}

public static class ContextMenuCleanerService
{
    public static string BackupDirectory => RegistryCleanerService.BackupDirectory;

    private static readonly (string SubPath, string ScopeKey, bool IsHandler)[] ScanTargets =
    {
        (@"*\shell", "file", true),
        (@"*\shellex\ContextMenuHandlers", "file", false),
        (@"Directory\shell", "folder", true),
        (@"Directory\shellex\ContextMenuHandlers", "folder", false),
        (@"Folder\shell", "folder", true),
        (@"Folder\shellex\ContextMenuHandlers", "folder", false),
        (@"Directory\Background\shell", "desktop", true),
        (@"Directory\Background\shellex\ContextMenuHandlers", "desktop", false),
        (@"DesktopBackground\Shell", "desktop_bg", true),
        (@"DesktopBackground\shellex\ContextMenuHandlers", "desktop_bg", false),
        (@"Drive\shell", "drive", true),
        (@"Drive\shellex\ContextMenuHandlers", "drive", false),
        (@"AllFilesystemObjects\shell", "allobjects", true),
        (@"AllFilesystemObjects\shellex\ContextMenuHandlers", "allobjects", false),
        (@"lnkfile\shell", "shortcut", true),
        (@"lnkfile\shellex\ContextMenuHandlers", "shortcut", false),
        (@"exefile\shell", "exe", true),
        (@"exefile\shellex\ContextMenuHandlers", "exe", false),
        (@"InternetShortcut\shell", "url", true),
        (@"InternetShortcut\shellex\ContextMenuHandlers", "url", false),
    };

    private static string ScopeDisplay(string key) => key switch
    {
        "file" => Strings.T("Tệp tin", "File"),
        "folder" => Strings.T("Thư mục", "Folder"),
        "desktop" => Strings.T("Nền thư mục (Desktop)", "Folder background (Desktop)"),
        "desktop_bg" => Strings.T("Nền Desktop", "Desktop background"),
        "drive" => Strings.T("Ổ đĩa", "Drive"),
        "allobjects" => Strings.T("Mọi đối tượng", "All objects"),
        "shortcut" => Strings.T("Lối tắt (.lnk)", "Shortcut (.lnk)"),
        "exe" => Strings.T("Tệp thực thi (.exe)", "Executable (.exe)"),
        "url" => Strings.T("Lối tắt web (.url)", "Web shortcut (.url)"),
        _ => key
    };

    // Các verb lõi của Windows — không nên xóa vì sẽ hỏng chức năng cơ bản (mở, in, chạy...).
    private static readonly HashSet<string> ProtectedVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "open", "opennew", "print", "printto", "edit", "explore", "find",
        "runas", "cmd", "AutoRun", "none", "pintohome", "pintostartscreen"
    };

    public static List<ContextMenuEntry> Scan()
    {
        var result = new List<ContextMenuEntry>();
        using var cr = Registry.ClassesRoot;

        foreach (var (subPath, scopeKey, isPlainShell) in ScanTargets)
        {
            try
            {
                using var key = cr.OpenSubKey(subPath, false);
                if (key == null) continue;

                foreach (var name in key.GetSubKeyNames())
                {
                    if (isPlainShell && ProtectedVerbs.Contains(name)) continue;

                    try
                    {
                        using var sub = key.OpenSubKey(name, false);
                        if (sub == null) continue;

                        string display = name;
                        string target = "";

                        string? defVal = sub.GetValue("")?.ToString();

                        if (isPlainShell)
                        {
                            string? muiVerb = sub.GetValue("MUIVerb")?.ToString();
                            display = !string.IsNullOrWhiteSpace(muiVerb) ? muiVerb
                                : !string.IsNullOrWhiteSpace(defVal) ? defVal!
                                : name;
                            using var cmdKey = sub.OpenSubKey("command", false);
                            target = cmdKey?.GetValue("")?.ToString() ?? "";
                        }
                        else
                        {
                            string clsid = Guid.TryParse(name, out _) ? name
                                : (!string.IsNullOrWhiteSpace(defVal) && Guid.TryParse(defVal, out _)) ? defVal!
                                : "";

                            if (!string.IsNullOrEmpty(clsid))
                            {
                                using var clsidKey = cr.OpenSubKey($@"CLSID\{clsid}", false);
                                string? friendly = clsidKey?.GetValue("")?.ToString();
                                if (!string.IsNullOrWhiteSpace(friendly)) display = friendly;
                                using var inproc = clsidKey?.OpenSubKey("InprocServer32", false);
                                target = inproc?.GetValue("")?.ToString() ?? "";
                            }
                            else if (!string.IsNullOrWhiteSpace(defVal))
                            {
                                display = defVal!;
                            }
                        }

                        result.Add(new ContextMenuEntry
                        {
                            Name = display,
                            Scope = ScopeDisplay(scopeKey),
                            RegPath = $@"HKCR\{subPath}\{name}",
                            Target = target,
                            IsHandler = !isPlainShell,
                            IsSystem = IsSystemEntry(target, display)
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }

        ScanPackagedComModernMenus(cr, result);

        return result
            .OrderBy(e => e.Scope, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ScanPackagedComModernMenus(RegistryKey cr, List<ContextMenuEntry> result)
    {
        try
        {
            using var pkgRoot = cr.OpenSubKey(@"PackagedCom\Package", false);
            if (pkgRoot == null) return;

            using var blockedKey = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", false);

            foreach (var pkgName in pkgRoot.GetSubKeyNames())
            {
                try
                {
                    using var classRoot = pkgRoot.OpenSubKey($@"{pkgName}\Class", false);
                    if (classRoot == null) continue;

                    foreach (var clsid in classRoot.GetSubKeyNames())
                    {
                        if (!Guid.TryParse(clsid, out _)) continue;
                        if (blockedKey?.GetValue(clsid) != null) continue;

                        using var clsidKey = classRoot.OpenSubKey(clsid, false);
                        string dllPath = clsidKey?.GetValue("DllPath")?.ToString() ?? "";
                        string shortName = pkgName.Split('_')[0];

                        result.Add(new ContextMenuEntry
                        {
                            Name = shortName,
                            Scope = Strings.T("Menu mới (Win 11)", "Modern Menu (Win 11)"),
                            RegPath = $@"HKCR\PackagedCom\Package\{pkgName}\Class\{clsid}",
                            Target = string.IsNullOrEmpty(dllPath) ? pkgName : dllPath,
                            IsHandler = true,
                            IsSystem = IsSystemEntry(dllPath, shortName) ||
                                       pkgName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
                                       pkgName.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase)
                        });
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>Mục của Windows: DLL nằm trong thư mục Windows, hoặc tên hiển thị dạng @file,-id (tài nguyên hệ thống, không có DLL riêng).</summary>
    private static bool IsSystemEntry(string target, string display)
    {
        if (!string.IsNullOrWhiteSpace(target))
            return target.TrimStart('"').StartsWith(WindowsDir, StringComparison.OrdinalIgnoreCase);
        return display.StartsWith("@", StringComparison.Ordinal);
    }

    private const string ScanMenuName = "WinCleanScanFolder";
    private static readonly string[] ScanMenuBasePaths =
    {
        @"Software\Classes\Directory\shell",
        @"Software\Classes\Directory\Background\shell"
    };

    /// <summary>Mục "Quét trùng lặp với WinClean" trên menu chuột phải của thư mục (đăng ký dưới HKCU, không cần quyền Admin).</summary>
    public static bool IsScanMenuRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{ScanMenuBasePaths[0]}\{ScanMenuName}", false);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetScanMenuRegistered(bool enable)
    {
        try
        {
            string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";
            if (string.IsNullOrWhiteSpace(exePath)) return false;

            foreach (var basePath in ScanMenuBasePaths)
            {
                string keyPath = $@"{basePath}\{ScanMenuName}";
                if (enable)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(keyPath, true);
                    if (key == null) return false;

                    key.SetValue("", Strings.T("Quét trùng lặp với WinClean", "Scan duplicates with WinClean"));
                    key.SetValue("Icon", $"\"{exePath}\",0");

                    using var cmdKey = key.CreateSubKey("command", true);
                    if (cmdKey == null) return false;
                    string targetArg = basePath.Contains("Background") ? "%V" : "%1";
                    cmdKey.SetValue("", $"\"{exePath}\" --scan-folder \"{targetArg}\"");
                }
                else
                {
                    Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private const string OpenAppMenuName = "WinCleanOpenApp";
    private static readonly string[] OpenAppMenuBasePaths =
    {
        @"Software\Classes\*\shell",
        @"Software\Classes\Directory\shell",
        @"Software\Classes\Directory\Background\shell",
        @"Software\Classes\Drive\shell",
    };

    /// <summary>Mục "Mở WinClean" chung trên menu chuột phải của mọi file/thư mục/ổ đĩa (đăng ký dưới HKCU, không cần quyền Admin).</summary>
    public static bool IsOpenAppMenuRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{OpenAppMenuBasePaths[0]}\{OpenAppMenuName}", false);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetOpenAppMenuRegistered(bool enable)
    {
        try
        {
            string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";
            if (string.IsNullOrWhiteSpace(exePath)) return false;

            foreach (var basePath in OpenAppMenuBasePaths)
            {
                string keyPath = $@"{basePath}\{OpenAppMenuName}";
                if (enable)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(keyPath, true);
                    if (key == null) return false;

                    key.SetValue("MUIVerb", "WinClean");
                    key.SetValue("Icon", $"\"{exePath}\",0");
                    key.SetValue("SubCommands", "");

                    (string id, string label, string arg)[] items = basePath switch
                    {
                        @"Software\Classes\*\shell" => new[]
                        {
                            ("01_shred", Strings.T("Xóa vĩnh viễn (Shredder)", "Shred File Permanently"), "--shred-file"),
                            ("02_encrypt", Strings.T("Mã hóa / Giải mã file", "Encrypt / Decrypt File"), "--encrypt-file"),
                            ("03_unlock", Strings.T("Kiểm tra khóa file", "Find File Lock"), "--unlock-file"),
                            ("04_split", Strings.T("Chia nhỏ / Ghép file", "Split / Merge File"), "--split-file"),
                            ("05_compress", Strings.T("Nén bằng WinClean (7-Zip)", "Compress with WinClean (7-Zip)"), "--compress"),
                            ("06_extract", Strings.T("Giải nén bằng WinClean (7-Zip)", "Extract with WinClean (7-Zip)"), "--extract"),
                            ("07_extract_smart", Strings.T("Giải nén thông minh (7-Zip)", "Smart Extract (7-Zip)"), "--extract-smart"),
                        },
                        @"Software\Classes\Drive\shell" => new[]
                        {
                            ("01_analyze", Strings.T("Phân tích dung lượng ổ đĩa", "Analyze Drive Space"), "--analyze-folder"),
                            ("02_chkdsk", Strings.T("Kiểm tra lỗi ổ đĩa (CHKDSK)", "Check Disk (CHKDSK)"), "--check-disk"),
                            ("03_defrag", Strings.T("Tối ưu / Chống phân mảnh", "Optimize / Defragment"), "--defrag-drive"),
                            ("04_undelete", Strings.T("Khôi phục file đã xóa", "Recover Deleted Files"), "--undelete-drive"),
                        },
                        _ => new[]
                        {
                            ("01_analyze", Strings.T("Phân tích dung lượng", "Analyze Folder Space"), "--analyze-folder"),
                            ("02_duplicates", Strings.T("Quét file trùng lặp", "Scan Duplicate Files"), "--scan-folder"),
                            ("03_empty", Strings.T("Tìm thư mục rỗng", "Find Empty Folders"), "--empty-folders"),
                            ("04_large", Strings.T("Tìm file dung lượng lớn", "Find Large Files"), "--large-files"),
                            ("05_unlock", Strings.T("Kiểm tra khóa thư mục", "Find Folder Lock"), "--unlock-file"),
                            ("06_shred", Strings.T("Phá hủy thư mục (Shredder)", "Shred Folder Permanently"), "--shred-file"),
                            ("07_compress", Strings.T("Nén thư mục (7-Zip)", "Compress Folder (7-Zip)"), "--compress"),
                        }
                    };

                    string targetArg = basePath.Contains("Background") ? "%V" : "%1";
                    using var shellKey = key.CreateSubKey("shell", true);
                    if (shellKey == null) return false;
                    foreach (var (id, label, arg) in items)
                    {
                        using var itemKey = shellKey.CreateSubKey(id, true);
                        if (itemKey == null) continue;
                        itemKey.SetValue("", label);
                        itemKey.SetValue("Icon", $"\"{exePath}\",0");
                        using var cmdKey = itemKey.CreateSubKey("command", true);
                        cmdKey?.SetValue("", $"\"{exePath}\" {arg} \"{targetArg}\"");
                    }
                }
                else
                {
                    Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string? BackupAndDelete(ContextMenuEntry entry)
    {
        string? backupPath = null;
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            string candidate = Path.Combine(BackupDirectory, $"ctxmenu_backup_{DateTime.Now:yyyy-MM-dd_HHmmss_fff}.reg");
            string exportTarget = entry.RegPath.Replace("HKCR\\", "HKEY_CLASSES_ROOT\\", StringComparison.OrdinalIgnoreCase);

            var psi = new ProcessStartInfo("reg.exe") { CreateNoWindow = true, UseShellExecute = false };
            psi.ArgumentList.Add("export");
            psi.ArgumentList.Add(exportTarget);
            psi.ArgumentList.Add(candidate);
            psi.ArgumentList.Add("/y");

            using (var proc = Process.Start(psi))
            {
                if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0 && File.Exists(candidate))
                    backupPath = candidate;
            }

            if (entry.RegPath.StartsWith(@"HKCR\PackagedCom\Package\", StringComparison.OrdinalIgnoreCase))
            {
                int lastSlash = entry.RegPath.LastIndexOf('\\');
                string clsid = lastSlash >= 0 ? entry.RegPath[(lastSlash + 1)..] : "";
                if (Guid.TryParse(clsid, out _))
                {
                    using var blocked = Registry.LocalMachine.CreateSubKey(
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", true);
                    blocked?.SetValue(clsid, $"Blocked by WinClean ({entry.Name})", RegistryValueKind.String);
                }
                return backupPath;
            }

            int firstSep = entry.RegPath.IndexOf('\\');
            string relativePath = entry.RegPath[(firstSep + 1)..];
            using var cr = Registry.ClassesRoot;
            cr.DeleteSubKeyTree(relativePath, throwOnMissingSubKey: false);

            return backupPath;
        }
        catch (Exception ex)
        {
            AppDataService.WriteLog("ContextMenu", "DeleteFailed", $"{entry.Name} ({entry.RegPath}): {ex.Message}", LogLevel.Warning);
            return null;
        }
    }

    /// <summary>Khởi động lại Windows Explorer để làm mới cache menu chuột phải và ghi log.</summary>
    public static bool RestartExplorer(string reason)
    {
        try
        {
            var explorers = Process.GetProcessesByName("explorer");
            foreach (var proc in explorers)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }

            System.Threading.Thread.Sleep(500);
            if (Process.GetProcessesByName("explorer").Length == 0)
            {
                Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
            }

            AppDataService.WriteLog("ContextMenu", "RestartExplorer", $"Explorer restarted ({reason})");
            return true;
        }
        catch (Exception ex)
        {
            AppDataService.WriteLog("ContextMenu", "RestartExplorer", $"Failed ({reason}): {ex.Message}", LogLevel.Warning);
            return false;
        }
    }

    public static (int Grouped, int Failed) GroupIntoSubmenu(IReadOnlyList<ContextMenuEntry> entries, string submenuName)
    {
        if (entries.Count == 0 || string.IsNullOrWhiteSpace(submenuName))
            return (0, 0);

        string safeKeyName = new string(submenuName.Trim().Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
        if (string.IsNullOrEmpty(safeKeyName))
            safeKeyName = "WinCleanGroup";

        int grouped = 0;
        int failed = 0;
        using var cr = Registry.ClassesRoot;

        foreach (var entry in entries)
        {
            if (entry.IsHandler || entry.IsSystem || !entry.RegPath.StartsWith(@"HKCR\", StringComparison.OrdinalIgnoreCase))
            {
                failed++;
                continue;
            }

            try
            {
                string relativePath = entry.RegPath[5..]; // strip "HKCR\"
                int lastSlash = relativePath.LastIndexOf('\\');
                if (lastSlash <= 0) { failed++; continue; }

                string parentShellPath = relativePath[..lastSlash];
                string itemKeyName = relativePath[(lastSlash + 1)..];

                using var srcKey = cr.OpenSubKey(relativePath, false);
                if (srcKey == null) { failed++; continue; }

                string? iconVal = srcKey.GetValue("Icon")?.ToString();
                using var cmdSrc = srcKey.OpenSubKey("command", false);
                string? cmdVal = cmdSrc?.GetValue("")?.ToString();
                if (string.IsNullOrWhiteSpace(cmdVal)) { failed++; continue; }

                using var groupKey = cr.CreateSubKey($@"{parentShellPath}\{safeKeyName}", true);
                if (groupKey == null) { failed++; continue; }

                if (groupKey.GetValue("MUIVerb") == null)
                    groupKey.SetValue("MUIVerb", submenuName.Trim(), RegistryValueKind.String);
                if (groupKey.GetValue("SubCommands") == null)
                    groupKey.SetValue("SubCommands", "", RegistryValueKind.String);
                if (groupKey.GetValue("Icon") == null && !string.IsNullOrWhiteSpace(iconVal))
                    groupKey.SetValue("Icon", iconVal, RegistryValueKind.String);

                using var subItemKey = cr.CreateSubKey($@"{parentShellPath}\{safeKeyName}\shell\{itemKeyName}", true);
                subItemKey?.SetValue("", entry.Name, RegistryValueKind.String);
                if (!string.IsNullOrWhiteSpace(iconVal))
                    subItemKey?.SetValue("Icon", iconVal, RegistryValueKind.String);

                using var subCmdKey = cr.CreateSubKey($@"{parentShellPath}\{safeKeyName}\shell\{itemKeyName}\command", true);
                subCmdKey?.SetValue("", cmdVal, RegistryValueKind.String);

                BackupAndDelete(entry);
                grouped++;
            }
            catch
            {
                failed++;
            }
        }

        return (grouped, failed);
    }
}
