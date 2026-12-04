using frm_cleanup.UI;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace frm_cleanup.Core;

public sealed class StartupEntry
{
    public string Name { get; init; } = "";
    public string Command { get; init; } = "";
    public string Location { get; init; } = "";
    public string Hive { get; init; } = "";
    public bool IsFolderItem { get; init; }
    public bool IsEnabled { get; set; } = true;
    public string Publisher { get; set; } = "";
    public string Impact { get; set; } = "";
    public int ImpactLevel { get; set; }
}

public static class StartupManagerService
{
    private const string RunSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private static readonly string[] HeavyKeywords =
    {
        "onedrive", "teams", "skype", "spotify", "discord", "steam", "adobe", "creative cloud",
        "epicgameslauncher", "dropbox", "zoom", "slack", "battle.net", "origin", "nvidia", "razer",
        "logi", "corsair", "itunes", "icloud", "antivirus", "avast", "avg", "mcafee", "norton"
    };

    public static List<StartupEntry> GetStartupEntries()
    {
        var list = new List<StartupEntry>();
        ReadRegistryRun(RegistryHive.CurrentUser, "HKCU", list);
        ReadRegistryRun(RegistryHive.LocalMachine, "HKLM", list);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "User Startup", list);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "All Users Startup", list);

        foreach (var entry in list)
            AnalyzeImpact(entry);

        return list;
    }

    private static string ExtractExePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return "";
        command = command.Trim();
        if (command.StartsWith("\""))
        {
            int end = command.IndexOf('"', 1);
            return end > 0 ? command[1..end] : command.Trim('"');
        }
        int space = command.IndexOf(' ');
        return space > 0 ? command[..space] : command;
    }

    private static void AnalyzeImpact(StartupEntry entry)
    {
        string exePath = ExtractExePath(entry.Command);
        long sizeBytes = 0;
        try
        {
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                entry.Publisher = string.IsNullOrWhiteSpace(info.CompanyName) ? "" : info.CompanyName!;
                sizeBytes = new FileInfo(exePath).Length;
            }
        }
        catch { }

        bool heavyByName = HeavyKeywords.Any(k =>
            entry.Name.Contains(k, StringComparison.OrdinalIgnoreCase) ||
            entry.Command.Contains(k, StringComparison.OrdinalIgnoreCase));

        if (heavyByName || sizeBytes > 50_000_000)
        {
            entry.Impact = Strings.T("Cao", "High");
            entry.ImpactLevel = 2;
        }
        else if (sizeBytes > 5_000_000)
        {
            entry.Impact = Strings.T("Trung bình", "Medium");
            entry.ImpactLevel = 1;
        }
        else
        {
            entry.Impact = Strings.T("Thấp", "Low");
            entry.ImpactLevel = 0;
        }
    }

    private static void ReadRegistryRun(RegistryHive hive, string hiveName, List<StartupEntry> list)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var runKey = baseKey.OpenSubKey(RunSubKey, false);
            if (runKey == null) return;

            using var approvedKey = baseKey.OpenSubKey(ApprovedSubKey, false);

            foreach (var name in runKey.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                string cmd = runKey.GetValue(name)?.ToString() ?? "";
                bool enabled = IsApprovedEnabled(approvedKey, name);

                list.Add(new StartupEntry
                {
                    Name = name,
                    Command = cmd,
                    Location = $"{hiveName}\\...\\Run",
                    Hive = hiveName,
                    IsFolderItem = false,
                    IsEnabled = enabled
                });
            }
        }
        catch { }
    }

    private static bool IsApprovedEnabled(RegistryKey? approvedKey, string valueName)
    {
        if (approvedKey == null) return true;
        try
        {
            if (approvedKey.GetValue(valueName) is byte[] bytes && bytes.Length > 0)
                return bytes[0] == 2; // 2 = Enabled, 3 = Disabled
        }
        catch { }
        return true;
    }

    private static void ReadStartupFolder(string folder, string label, List<StartupEntry> list)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                string name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new StartupEntry
                {
                    Name = Path.GetFileNameWithoutExtension(file),
                    Command = file,
                    Location = label,
                    Hive = folder,
                    IsFolderItem = true,
                    IsEnabled = true
                });
            }
        }
        catch { }
    }

    public static bool SetEnabled(StartupEntry entry, bool enable)
    {
        if (entry.IsFolderItem) return false;
        try
        {
            var hive = entry.Hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var approvedKey = baseKey.CreateSubKey(ApprovedSubKey, true);
            if (approvedKey == null) return false;

            byte[] data = new byte[12];
            data[0] = (byte)(enable ? 2 : 3);
            approvedKey.SetValue(entry.Name, data, RegistryValueKind.Binary);
            entry.IsEnabled = enable;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private const string SelfRunValueName = "WinClean";
    private const string SelfTaskName = "WinCleanAutoStart";

    /// <summary>
    /// Đăng ký/gỡ chính ứng dụng này để tự khởi động khi Windows khởi động, tùy chọn kèm --minimized
    /// (ẩn hoàn toàn, không hiện bảng) hoặc không (hiện bảng to như mở tay).
    /// Dùng Task Scheduler (trigger "At log on", "Run with highest privileges") thay vì Registry Run key,
    /// vì app yêu cầu quyền Admin (requireAdministrator trong manifest) — Run key sẽ bị UAC chặn khi tự khởi động,
    /// còn Task Scheduler được phép elevate ẩn vì người dùng đã đồng ý 1 lần lúc tạo task (giống Dropbox/Logitech...).
    /// </summary>
    public static bool SetSelfAutoStart(bool enable, bool startMinimized = true)
    {
        // Dọn registry Run key cũ nếu còn sót từ bản trước, tránh chạy app 2 lần.
        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(RunSubKey, true);
            runKey?.DeleteValue(SelfRunValueName, false);
        }
        catch { }

        if (!enable)
            return RunSchtasks($"/delete /tn \"{SelfTaskName}\" /f");

        string exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? "";
        if (string.IsNullOrWhiteSpace(exePath)) return false;

        string args = startMinimized ? " --minimized" : "";
        return RunSchtasks($"/create /tn \"{SelfTaskName}\" /tr \"\\\"{exePath}\\\"{args}\" /sc onlogon /rl highest /f");
    }

    private static bool RunSchtasks(string arguments)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = System.Diagnostics.Process.Start(psi);
            p?.WaitForExit(10000);
            return p?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool DeleteEntry(StartupEntry entry)
    {
        try
        {
            if (entry.IsFolderItem)
            {
                if (File.Exists(entry.Command)) File.Delete(entry.Command);
                return true;
            }

            var hive = entry.Hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var runKey = baseKey.OpenSubKey(RunSubKey, true);
            runKey?.DeleteValue(entry.Name, false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
