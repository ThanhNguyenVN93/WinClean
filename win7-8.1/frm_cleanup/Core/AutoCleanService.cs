using System;
using System.Linq;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

/// <summary>Đăng ký 1 Task Scheduler chạy hàng ngày ở giờ đã chọn để tự dọn rác (Temp Files) định kỳ,
/// không cần người dùng tự mở app. Vì app chạy Admin (requireAdministrator), phải dùng Task Scheduler
/// (/rl highest) giống StartupManagerService.SetSelfAutoStart, Run key sẽ bị UAC chặn.
/// Task luôn chạy mỗi ngày, nhưng RunHeadlessCleanAsync tự kiểm tra AutoCleanLastRunUtc + AutoCleanIntervalDays
/// để quyết định có thực sự dọn hay bỏ qua - nhờ vậy người dùng chọn "mỗi 3 ngày/mỗi tuần" vẫn hoạt động đúng
/// mà không cần cú pháp lịch phức tạp của schtasks.</summary>
public static class AutoCleanService
{
    private const string TaskName = "WinCleanAutoClean";

    public static bool SetSchedule(bool enable, int hour)
    {
        if (!enable)
            return RunSchtasks($"/delete /tn \"{TaskName}\" /f");

        string exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? "";
        if (string.IsNullOrWhiteSpace(exePath)) return false;

        int h = MathCompat.Clamp(hour, 0, 23);
        string time = $"{h:00}:00";
        return RunSchtasks($"/create /tn \"{TaskName}\" /tr \"\\\"{exePath}\\\" --autoclean\" /sc daily /st {time} /rl highest /f");
    }

    /// <summary>Được gọi khi app khởi động với cờ --autoclean (do Task Scheduler kích hoạt). Chỉ thực sự
    /// dọn nếu đã đủ số ngày theo AutoCleanIntervalDays kể từ lần dọn trước; luôn chạy ẩn, không hiện UI.</summary>
    public static async Task RunHeadlessCleanAsync()
    {
        var settings = AppDataService.LoadSettings();
        if (!settings.AutoCleanEnabled) return;

        if (settings.AutoCleanLastRunUtc is { } last &&
            (DateTime.UtcNow - last).TotalDays < settings.AutoCleanIntervalDays)
        {
            return; // chưa tới lịch
        }

        try
        {
            var items = TempCleanerService.GetAllItems();
            await TempCleanerService.ScanAsync(items);
            foreach (var item in items) item.IsSelected = item.FoundFiles > 0;

            var (deletedFiles, freedBytes, skippedFiles) = await TempCleanerService.CleanAsync(items);

            settings.AutoCleanLastRunUtc = DateTime.UtcNow;
            AppDataService.SaveSettings(settings);

            AppDataService.WriteLog("AutoClean", "Run",
                UI.Strings.T(
                    $"Đã xóa {deletedFiles} file, giải phóng {UI.UiHelpers.FormatBytes(freedBytes)}, bỏ qua {skippedFiles} file",
                    $"Deleted {deletedFiles} files, freed {UI.UiHelpers.FormatBytes(freedBytes)}, skipped {skippedFiles} files"));
        }
        catch (Exception ex)
        {
            AppDataService.WriteLog("AutoClean", "Error", ex.Message, LogLevel.Error);
        }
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
}
