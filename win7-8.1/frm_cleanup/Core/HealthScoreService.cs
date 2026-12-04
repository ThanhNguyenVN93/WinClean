using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class HealthReport
{
    public int Score { get; init; }
    public int RamScore { get; init; }
    public int DiskScore { get; init; }
    public int StartupScore { get; init; }
    public int ServicesScore { get; init; }

    public uint RamUsedPercent { get; init; }
    public double DiskFreePercent { get; init; }
    public int StartupEnabledCount { get; init; }
    public int ServicesOptimizable { get; init; }

    public List<string> Tips { get; init; } = new();
}

/// <summary>
/// Tính điểm "sức khỏe" máy dựa trên các chỉ số nhẹ (không quét Registry/File đầy đủ)
/// để có thể hiển thị ngay khi mở app mà không làm chậm UI.
/// </summary>
public static class HealthScoreService
{
    public static Task<HealthReport> ComputeAsync()
    {
        return Task.Run(() =>
        {
            var mem = MemoryOptimizerService.GetMemorySnapshot();
            int ramScore = Clamp(100 - (int)mem.UsedPercent);

            double diskFreePercent = GetSystemDiskFreePercent();
            int diskScore = Clamp((int)Math.Round(diskFreePercent * 1.5));

            int startupEnabled = StartupManagerService.GetStartupEntries().Count(e => e.IsEnabled);
            int startupScore = Clamp(100 - startupEnabled * 8);

            var curatedSafe = ServiceOptimizerService.Curated.Where(kv => kv.Value.Risk == ServiceRisk.Safe).ToList();
            int servicesOptimizable = 0;
            int servicesScore = 100;
            if (curatedSafe.Count > 0)
            {
                int stillEnabled = 0;
                foreach (var kv in curatedSafe)
                {
                    try
                    {
                        using var sc = new ServiceController(kv.Key);
                        if (sc.StartType != ServiceStartMode.Disabled) stillEnabled++;
                    }
                    catch { /* service not present on this machine */ }
                }
                servicesOptimizable = stillEnabled;
                servicesScore = Clamp(100 - (stillEnabled * 100 / curatedSafe.Count));
            }

            int overall = Clamp((int)Math.Round(
                ramScore * 0.30 +
                diskScore * 0.25 +
                startupScore * 0.25 +
                servicesScore * 0.20));

            var tips = new List<string>();
            if (ramScore < 60)
                tips.Add(Strings.T($"RAM đang dùng {mem.UsedPercent}% — thử Memory Optimizer để giải phóng.", $"RAM usage is {mem.UsedPercent}% — try Memory Optimizer to free some up."));
            if (diskScore < 60)
                tips.Add(Strings.T($"Ổ đĩa hệ thống chỉ còn {diskFreePercent:F0}% trống — dọn file tạm để lấy thêm dung lượng.", $"System drive only has {diskFreePercent:F0}% free — clean temp files to reclaim space."));
            if (startupScore < 60)
                tips.Add(Strings.T($"Có {startupEnabled} ứng dụng khởi động cùng Windows — tắt bớt ở Startup Manager để khởi động nhanh hơn.", $"{startupEnabled} apps launch at Windows startup — disable some in Startup Manager for a faster boot."));
            if (servicesOptimizable > 0)
                tips.Add(Strings.T($"Còn {servicesOptimizable} service an toàn chưa tắt — vào Service Optimizer để áp dụng.", $"{servicesOptimizable} safe-to-disable services are still running — apply them in Service Optimizer."));
            if (tips.Count == 0)
                tips.Add(Strings.T("Máy đang ở trạng thái tối ưu tốt!", "Your system is in great shape!"));

            return new HealthReport
            {
                Score = overall,
                RamScore = ramScore,
                DiskScore = diskScore,
                StartupScore = startupScore,
                ServicesScore = servicesScore,
                RamUsedPercent = mem.UsedPercent,
                DiskFreePercent = diskFreePercent,
                StartupEnabledCount = startupEnabled,
                ServicesOptimizable = servicesOptimizable,
                Tips = tips,
            };
        });
    }

    private static double GetSystemDiskFreePercent()
    {
        try
        {
            string systemDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
            var drive = new DriveInfo(systemDrive);
            if (!drive.IsReady || drive.TotalSize <= 0) return 100;
            return drive.AvailableFreeSpace * 100.0 / drive.TotalSize;
        }
        catch
        {
            return 100;
        }
    }

    private static int Clamp(int value) => Math.Max(0, Math.Min(100, value));
}
