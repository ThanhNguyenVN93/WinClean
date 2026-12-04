using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace frm_cleanup.Core;

public sealed class UpdateHistoryItem
{
    public string KbId { get; init; } = "";
    public string Description { get; init; } = "";
    public DateTime InstalledOn { get; init; }
    public string InstalledBy { get; init; } = "";
    public string SupportUrl { get; init; } = "";
}

public static class WindowsUpdateService
{
    private const string PolicyKeyPath = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string AuKeyPath = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";

    /// <summary>Lấy danh sách update đã cài gần đây qua WMI Win32_QuickFixEngineering (nhanh, không cần COM Update Agent).</summary>
    public static List<UpdateHistoryItem> GetRecentUpdates(int count = 30)
    {
        var list = new List<UpdateHistoryItem>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT HotFixID, Description, InstalledOn, InstalledBy, Caption FROM Win32_QuickFixEngineering");
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                using (mo)
                {
                    DateTime installedOn = DateTime.MinValue;
                    var raw = mo["InstalledOn"]?.ToString();
                    if (!string.IsNullOrEmpty(raw)) DateTime.TryParse(raw, out installedOn);

                    list.Add(new UpdateHistoryItem
                    {
                        KbId = mo["HotFixID"]?.ToString() ?? "",
                        Description = mo["Description"]?.ToString() ?? "",
                        InstalledOn = installedOn,
                        InstalledBy = mo["InstalledBy"]?.ToString() ?? "",
                        SupportUrl = mo["Caption"]?.ToString() ?? "",
                    });
                }
            }
        }
        catch { }

        return list.OrderByDescending(u => u.InstalledOn).Take(count).ToList();
    }

    /// <summary>Đang bị tạm dừng cập nhật (Pause updates) hay không, theo registry policy do Windows ghi khi bật tính năng này trong Settings.</summary>
    public static bool IsPaused()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings");
            var raw = key?.GetValue("PauseUpdatesExpiryTime") as string;
            if (string.IsNullOrEmpty(raw)) return false;
            return DateTime.TryParse(raw, out var expiry) && expiry > DateTime.Now;
        }
        catch { return false; }
    }

    public static DateTime? GetPauseExpiry()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings");
            var raw = key?.GetValue("PauseUpdatesExpiryTime") as string;
            if (string.IsNullOrEmpty(raw)) return null;
            return DateTime.TryParse(raw, out var expiry) ? expiry : null;
        }
        catch { return null; }
    }

    /// <summary>Tạm dừng update bằng cách set policy no-auto-update kèm ngày hết hạn (giống nút Pause for N days trong Settings).</summary>
    public static bool PauseFor(int days)
    {
        try
        {
            var nowUtc = DateTime.UtcNow;
            var expiryUtc = nowUtc.AddDays(days);
            using var uxKey = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", writable: true);
            uxKey?.SetValue("PauseUpdatesExpiryTime", expiryUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"), RegistryValueKind.String);
            uxKey?.SetValue("PauseUpdatesStartTime", nowUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"), RegistryValueKind.String);

            using var auKey = Registry.LocalMachine.CreateSubKey(AuKeyPath, writable: true);
            auKey?.SetValue("NoAutoUpdate", 1, RegistryValueKind.DWord);
            return true;
        }
        catch { return false; }
    }

    public static bool ResumeUpdates()
    {
        try
        {
            using var uxKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", writable: true);
            uxKey?.DeleteValue("PauseUpdatesExpiryTime", throwOnMissingValue: false);
            uxKey?.DeleteValue("PauseUpdatesStartTime", throwOnMissingValue: false);

            using var auKey = Registry.LocalMachine.OpenSubKey(AuKeyPath, writable: true);
            auKey?.DeleteValue("NoAutoUpdate", throwOnMissingValue: false);
            return true;
        }
        catch { return false; }
    }

    public static void OpenWindowsUpdateSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true });
        }
        catch { }
    }

    public enum KbUninstallOutcome { Success, RebootRequired, NotFound, Failed }

    /// <summary>
    /// Gỡ 1 bản update cụ thể qua wusa.exe (chỉ gỡ được trong khoảng thời gian Windows còn giữ gói uninstall —
    /// thường ~10 ngày sau khi cài, giống giới hạn của "Uninstall updates" trong Settings gốc). App đã chạy
    /// elevated (app.manifest requireAdministrator) nên tiến trình con kế thừa quyền, không cần runas thêm.
    /// </summary>
    public static Task<(KbUninstallOutcome Outcome, int ExitCode)> UninstallKbAsync(string kbId)
    {
        return Task.Run(() =>
        {
            string numeric = kbId.TrimStart('K', 'B', 'k', 'b');
            if (string.IsNullOrEmpty(numeric) || !numeric.All(char.IsDigit))
                return (KbUninstallOutcome.Failed, -1);

            try
            {
                using var proc = Process.Start(new ProcessStartInfo("wusa.exe")
                {
                    Arguments = $"/uninstall /kb:{numeric} /quiet /norestart",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                if (proc == null) return (KbUninstallOutcome.Failed, -1);
                if (!proc.WaitForExit(120000))
                {
                    try { proc.Kill(); } catch { }
                    return (KbUninstallOutcome.Failed, -1);
                }
                int exitCode = proc.ExitCode;

                var outcome = exitCode switch
                {
                    0 => KbUninstallOutcome.Success,
                    3010 => KbUninstallOutcome.RebootRequired,
                    2359302 => KbUninstallOutcome.NotFound, // 0x80240022 — gói uninstall không còn (đã bị bản mới đè lên)
                    _ => KbUninstallOutcome.Failed,
                };
                return (outcome, exitCode);
            }
            catch
            {
                return (KbUninstallOutcome.Failed, -1);
            }
        });
    }

    public static Task<string> CheckForUpdatesNowAsync()
    {
        return Task.Run(() =>
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo("powershell.exe")
                {
                    Arguments = "-NoProfile -WindowStyle Hidden -Command \"(New-Object -ComObject Microsoft.Update.AutoUpdate).DetectNow()\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                if (proc == null) return "error";
                if (!proc.WaitForExit(15000))
                {
                    try { proc.Kill(); } catch { }
                    return "timeout";
                }
                return proc.ExitCode == 0 ? "ok" : "error";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        });
    }
}
