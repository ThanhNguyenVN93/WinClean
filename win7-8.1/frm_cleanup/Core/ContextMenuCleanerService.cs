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
                            display = !string.IsNullOrWhiteSpace(muiVerb) ? muiVerb!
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
                                if (!string.IsNullOrWhiteSpace(friendly)) display = friendly!;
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

        return result
            .OrderBy(e => e.Scope, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>Mục của Windows: DLL nằm trong thư mục Windows, hoặc tên hiển thị dạng @file,-id (tài nguyên hệ thống, không có DLL riêng).</summary>
    private static bool IsSystemEntry(string target, string display) =>
        (!string.IsNullOrWhiteSpace(target) && target.StartsWith(WindowsDir, StringComparison.OrdinalIgnoreCase))
        || display.StartsWith("@", StringComparison.Ordinal);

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
            string exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";
            if (string.IsNullOrWhiteSpace(exePath)) return false;

            foreach (var basePath in ScanMenuBasePaths)
            {
                string keyPath = $@"{basePath}\{ScanMenuName}";
                if (enable)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(keyPath, true);
                    if (key == null) return false;

                    key.SetValue("", Strings.T("• Quét trùng lặp với WinClean", "• Scan duplicates with WinClean"));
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
            using var currentProc = Process.GetCurrentProcess();
            string exePath = currentProc.MainModule?.FileName ?? System.Windows.Forms.Application.ExecutablePath ?? "";
            if (string.IsNullOrWhiteSpace(exePath)) return false;

            foreach (var basePath in OpenAppMenuBasePaths)
            {
                string keyPath = $@"{basePath}\{OpenAppMenuName}";
                if (enable)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(keyPath, true);
                    if (key == null) return false;

                    key.SetValue("", Strings.T("• Mở WinClean", "• Open WinClean"));
                    key.SetValue("Icon", $"\"{exePath}\",0");

                    using var cmdKey = key.CreateSubKey("command", true);
                    if (cmdKey == null) return false;
                    cmdKey.SetValue("", $"\"{exePath}\"");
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
            string exportTarget = entry.RegPath.Replace("HKCR\\", "HKEY_CLASSES_ROOT\\");

            var psi = new ProcessStartInfo("reg.exe") { CreateNoWindow = true, UseShellExecute = false };
            psi.AddArg("export");
            psi.AddArg(exportTarget);
            psi.AddArg(candidate);
            psi.AddArg("/y");

            using (var proc = Process.Start(psi))
            {
                if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0 && File.Exists(candidate))
                    backupPath = candidate;
            }

            int firstSep = entry.RegPath.IndexOf('\\');
            string relativePath = entry.RegPath[(firstSep + 1)..];
            using var cr = Registry.ClassesRoot;
            cr.DeleteSubKeyTree(relativePath, throwOnMissingSubKey: false);

            return backupPath;
        }
        catch
        {
            return backupPath;
        }
    }
}
