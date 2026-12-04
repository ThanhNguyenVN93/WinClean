using frm_cleanup.UI;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class SoftwareHealthSnapshot
{
    public DateTime Date { get; set; }
    public int Score { get; set; }
}

public sealed class SoftwareHealthReport
{
    public int Score { get; init; }

    public int UpdateScore { get; init; }
    public int AutorunsScore { get; init; }
    public int RebootScore { get; init; }

    public int DaysSinceLastUpdate { get; init; } = -1;
    public int UnsignedAutorunsCount { get; init; }
    public int TotalAutorunsCount { get; init; }
    public bool PendingReboot { get; init; }

    public List<string> Tips { get; init; } = new();
}

/// <summary>Chấm điểm "sức khỏe phần mềm" của máy (khác với HealthScoreService vốn chấm hiệu năng
/// phần cứng/RAM/disk): dựa trên Windows Update gần nhất, số mục tự khởi động chưa ký số, và việc máy
/// đang chờ khởi động lại để áp dụng thay đổi hay chưa.
/// LƯU Ý: không kiểm tra trạng thái Windows Defender (vd Get-MpComputerStatus) - việc 1 ứng dụng tự truy
/// vấn trạng thái antivirus là hành vi điển hình các phần mềm độc hại hay làm trước khi tấn công, nên dễ bị
/// các engine heuristic (vd Kaspersky "PDM:Trojan.Win32.Generic") gắn cờ nhầm trên app chưa ký số như app
/// này - bỏ hẳn để tránh false positive thay vì cố xử lý.</summary>
public static class SoftwareHealthService
{
    public static Task<SoftwareHealthReport> ComputeAsync() => Task.Run(() =>
    {
        int daysSinceUpdate = GetDaysSinceLastUpdate();
        int updateScore = daysSinceUpdate < 0 ? 70 : Clamp(100 - daysSinceUpdate);

        var autorunEntries = AutorunsService.GetAllAsync().GetAwaiter().GetResult();
        int unsignedCount = autorunEntries.Count(e => e.IsSigned == false);
        int totalCount = autorunEntries.Count;
        int autorunsScore = totalCount == 0 ? 100 : Clamp(100 - unsignedCount * 100 / totalCount);

        bool pendingReboot = IsPendingReboot();
        int rebootScore = pendingReboot ? 40 : 100;

        int overall = Clamp((int)Math.Round(
            updateScore * 0.40 +
            autorunsScore * 0.35 +
            rebootScore * 0.25));

        var tips = new List<string>();
        if (updateScore < 70)
            tips.Add(Strings.T($"Đã {daysSinceUpdate} ngày chưa cập nhật Windows — vào Windows Update để kiểm tra bản vá mới.", $"{daysSinceUpdate} days since the last Windows Update — check Windows Update for new patches."));
        if (unsignedCount > 0)
            tips.Add(Strings.T($"Có {unsignedCount}/{totalCount} mục tự khởi động chưa ký số — kiểm tra ở tab Autoruns.", $"{unsignedCount}/{totalCount} autostart entries are unsigned — review them in the Autoruns tab."));
        if (pendingReboot)
            tips.Add(Strings.T("Máy đang chờ khởi động lại để áp dụng cập nhật/driver đã cài.", "A restart is pending to finish applying installed updates/drivers."));
        if (tips.Count == 0)
            tips.Add(Strings.T("Phần mềm hệ thống đang ở trạng thái tốt!", "Your system software is in great shape!"));

        return new SoftwareHealthReport
        {
            Score = overall,
            UpdateScore = updateScore,
            AutorunsScore = autorunsScore,
            RebootScore = rebootScore,
            DaysSinceLastUpdate = daysSinceUpdate,
            UnsignedAutorunsCount = unsignedCount,
            TotalAutorunsCount = totalCount,
            PendingReboot = pendingReboot,
            Tips = tips,
        };
    }).ContinueWith(t => { SaveTodaySnapshot(t.Result.Score); return t.Result; });

    private static string HistoryFilePath => Path.Combine(AppDataService.AppDir, "software_health_history.json");
    private static readonly object HistoryIoLock = new();
    private const int MaxHistoryDays = 90;

    private static void SaveTodaySnapshot(int score)
    {
        lock (HistoryIoLock)
        {
            try
            {
                var history = LoadHistoryInternal();
                var today = DateTime.Today;
                history.RemoveAll(h => h.Date == today);
                history.Add(new SoftwareHealthSnapshot { Date = today, Score = score });
                history = history.OrderBy(h => h.Date).TakeLast(MaxHistoryDays).ToList();
                Directory.CreateDirectory(AppDataService.AppDir);
                File.WriteAllText(HistoryFilePath, JsonSerializer.Serialize(history));
            }
            catch { }
        }
    }

    private static List<SoftwareHealthSnapshot> LoadHistoryInternal()
    {
        try
        {
            if (File.Exists(HistoryFilePath))
            {
                var json = File.ReadAllText(HistoryFilePath);
                return JsonSerializer.Deserialize<List<SoftwareHealthSnapshot>>(json) ?? new();
            }
        }
        catch { }
        return new();
    }

    public static List<SoftwareHealthSnapshot> LoadHistory()
    {
        lock (HistoryIoLock) return LoadHistoryInternal();
    }

    private static int GetDaysSinceLastUpdate()
    {
        try
        {
            var latest = WindowsUpdateService.GetRecentUpdates(50)
                .Where(u => u.InstalledOn > DateTime.MinValue)
                .OrderByDescending(u => u.InstalledOn)
                .FirstOrDefault();
            if (latest == null) return -1;
            return Math.Max(0, (DateTime.Now - latest.InstalledOn).Days);
        }
        catch { return -1; }
    }

    private static bool IsPendingReboot()
    {
        try
        {
            using var cbs = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            if (cbs != null) return true;

            using var wu = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            if (wu != null) return true;

            using var sm = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
            var pending = sm?.GetValue("PendingFileRenameOperations") as string[];
            if (pending is { Length: > 0 }) return true;

            return false;
        }
        catch { return false; }
    }

    private static int Clamp(int value) => Math.Max(0, Math.Min(100, value));
}
