using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using frm_cleanup.UI;

namespace frm_cleanup.Core;

public sealed class RestorePointInfo
{
    public int SequenceNumber { get; set; }
    public string Description { get; set; } = "";
    public DateTime CreationTime { get; set; }
    public string RestorePointType { get; set; } = "";
}

/// <summary>Tạo/xem điểm khôi phục hệ thống qua PowerShell (Checkpoint-Computer/Get-ComputerRestorePoint).
/// Việc khôi phục thật sự cần khởi động lại vào WinRE nên không tự làm trong app — chỉ mở trình khôi phục gốc
/// của Windows (rstrui.exe) để user tự chọn điểm và xác nhận, an toàn hơn tự động hoá.</summary>
public static class SystemRestoreService
{
    private static (int ExitCode, string Output, string Error) RunPowerShell(string command)
    {
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
        var psi = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var proc = Process.Start(psi)!;
        var errTask = proc.StandardError.ReadToEndAsync();
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        string error = errTask.GetAwaiter().GetResult();
        return (proc.ExitCode, output, error);
    }

    public static (bool Success, string Message) CreateRestorePoint(string description)
    {
        string safeDesc = description.Replace("'", "''");
        var (exitCode, output, error) = RunPowerShell(
            $"$ProgressPreference = 'SilentlyContinue'; Checkpoint-Computer -Description '{safeDesc}' -RestorePointType MODIFY_SETTINGS");

        if (exitCode == 0 && string.IsNullOrWhiteSpace(error))
            return (true, Strings.T("Đã tạo điểm khôi phục thành công.", "Restore point created successfully."));

        // Windows mặc định giới hạn tạo tối đa 1 điểm/24h (1440 phút) - lỗi này thường gặp nhất
        if (error.Contains("frequently", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("frequently", StringComparison.OrdinalIgnoreCase) ||
            error.Contains("1440 minutes", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("1440 minutes", StringComparison.OrdinalIgnoreCase))
            return (false, Strings.T("Windows giới hạn chỉ tạo 1 điểm khôi phục mỗi 24 giờ. Đã có điểm nào đó tạo gần đây rồi.",
                "Windows only allows creating one restore point every 24 hours. One was likely already created recently."));

        return (false, string.IsNullOrWhiteSpace(error) ? output : error);
    }

    public static List<RestorePointInfo> ListRestorePoints()
    {
        var (_, output, _) = RunPowerShell("Get-ComputerRestorePoint | ConvertTo-Json -Compress");
        var result = new List<RestorePointInfo>();
        if (string.IsNullOrWhiteSpace(output)) return result;

        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;

            foreach (var el in root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : System.Linq.Enumerable.Repeat(root, 1))
            {
                var rp = new RestorePointInfo
                {
                    SequenceNumber = el.TryGetProperty("SequenceNumber", out var sn) ? sn.GetInt32() : 0,
                    Description = el.TryGetProperty("Description", out var d) ? d.GetString() ?? "" : "",
                    RestorePointType = el.TryGetProperty("RestorePointType", out var t) ? t.ToString() : "",
                };
                if (el.TryGetProperty("CreationTime", out var ct) && ct.ValueKind == JsonValueKind.String)
                {
                    string ctStr = ct.GetString() ?? "";
                    // Get-ComputerRestorePoint trả CreationTime dạng WMI DMTF: "yyyyMMddHHmmss.ffffff+UUU"
                    // (KHÔNG phải "/Date(epochMs)/" của .NET DateTime) - 14 chữ số đầu là ngày giờ local.
                    var match = System.Text.RegularExpressions.Regex.Match(ctStr, @"^(\d{14})");
                    if (match.Success && DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMddHHmmss",
                            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt))
                        rp.CreationTime = dt;
                }
                result.Add(rp);
            }
        }
        catch { }

        result.Sort((a, b) => b.SequenceNumber.CompareTo(a.SequenceNumber));
        return result;
    }

    public static bool IsProtectionLikelyEnabled()
    {
        var (exitCode, output, error) = RunPowerShell("Get-ComputerRestorePoint | Measure-Object | Select-Object -ExpandProperty Count");
        // Nếu lệnh chạy được (dù trả về 0) nghĩa là System Restore đang bật; nếu lỗi service/WMI thì coi như đang tắt.
        return exitCode == 0 && !error.Contains("disabled", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Kiểm tra protection có bật trên ổ hệ thống (thường là C:) không, qua registry
    /// (nhanh, không cần spawn PowerShell) — mỗi ổ bật protection có 1 key RPSessionInterval dưới SPP\Clients.</summary>
    public static bool IsProtectionEnabledOnSystemDrive()
    {
        try
        {
            string sysDrive = Path_GetSystemDriveLetter();
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients");
            if (key == null) return false;
            foreach (var valueName in key.GetValueNames())
            {
                if (key.GetValue(valueName) is string[] vals)
                    foreach (var v in vals)
                        if (v.Contains(sysDrive, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch { }
        return false;
    }

    private static string Path_GetSystemDriveLetter() =>
        Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";

    /// <summary>Tự bật System Protection cho ổ hệ thống qua Enable-ComputerRestore; nếu cmdlet lỗi
    /// (một số bản Windows/Server ẩn cmdlet này), fallback gọi thẳng WMI SystemRestore.Enable() qua COM.</summary>
    public static (bool Success, string Message) EnableProtection(string? drive = null)
    {
        drive ??= Path_GetSystemDriveLetter() + "\\";
        string safeDrive = drive.Replace("'", "''");
        var (exitCode, _, error) = RunPowerShell($"Enable-ComputerRestore -Drive '{safeDrive}'");
        if (exitCode == 0 && string.IsNullOrWhiteSpace(error))
            return (true, Strings.T($"Đã bật System Protection cho ổ {drive}.", $"Enabled System Protection for drive {drive}."));

        // Fallback: gọi thẳng WMI SystemRestore.Enable (hoạt động cả khi Enable-ComputerRestore bị ẩn/lỗi)
        var (exitCode2, _, error2) = RunPowerShell(
            $"$sr = [WmiClass]'\\\\.\\root\\default:SystemRestore'; $sr.Enable('{safeDrive}') | Out-Null");
        if (exitCode2 == 0 && string.IsNullOrWhiteSpace(error2))
            return (true, Strings.T($"Đã bật System Protection cho ổ {drive} (qua WMI).", $"Enabled System Protection for drive {drive} (via WMI)."));

        return (false, string.IsNullOrWhiteSpace(error2) ? error : error2);
    }

    /// <summary>Mở trình khôi phục hệ thống gốc của Windows để user tự chọn điểm và xác nhận khôi phục.</summary>
    public static void OpenRestoreWizard()
    {
        Process.Start(new ProcessStartInfo("rstrui.exe") { UseShellExecute = true });
    }

    /// <summary>Mở màn hình cấu hình System Protection gốc của Windows (bật/tắt, chọn ổ đĩa, dung lượng).</summary>
    public static void OpenProtectionSettings()
    {
        Process.Start(new ProcessStartInfo("SystemPropertiesProtection.exe") { UseShellExecute = true });
    }
}
