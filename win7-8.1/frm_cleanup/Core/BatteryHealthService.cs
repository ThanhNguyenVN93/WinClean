using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class BatteryHealthReport
{
    public bool HasBattery { get; init; }
    public string Name { get; init; } = "";
    public uint DesignCapacityMwh { get; init; }
    public uint FullChargeCapacityMwh { get; init; }
    public uint CycleCount { get; init; }
    public int HealthPercent { get; init; }
    public int ChargePercent { get; init; }
}

/// <summary>Đọc tình trạng hao mòn pin qua namespace WMI root\wmi (BatteryStaticData/BatteryFullChargedCapacity/
/// BatteryCycleCount) - đây là API hệ thống chuẩn của Windows cho driver pin ACPI, không phải lệnh ATA/NVMe thô
/// nên hoạt động với hầu hết laptop. Máy bàn/không có pin sẽ trả về HasBattery = false.</summary>
public static class BatteryHealthService
{
    public static Task<BatteryHealthReport> GetReportAsync() => Task.Run(() =>
    {
        try
        {
            uint designCapacity = ReadUintProperty(@"root\wmi", "BatteryStaticData", "DesignedCapacity");
            uint fullChargeCapacity = ReadUintProperty(@"root\wmi", "BatteryFullChargedCapacity", "FullChargedCapacity");
            uint cycleCount = ReadUintProperty(@"root\wmi", "BatteryCycleCount", "CycleCount");

            string name = "";
            int chargePercent = 0;
            using (var searcher = new ManagementObjectSearcher("SELECT Name, EstimatedChargeRemaining FROM Win32_Battery"))
            using (var results = searcher.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    using (mo)
                    {
                        name = mo["Name"]?.ToString() ?? "";
                        chargePercent = mo["EstimatedChargeRemaining"] is null ? 0 : Convert.ToInt32(mo["EstimatedChargeRemaining"]);
                        break;
                    }
                }
            }

            if (designCapacity == 0 || fullChargeCapacity == 0)
            {
                return new BatteryHealthReport { HasBattery = !string.IsNullOrEmpty(name), Name = name, ChargePercent = chargePercent };
            }

            int health = (int)Math.Round(fullChargeCapacity * 100.0 / designCapacity);
            health = Math.Max(0, Math.Min(100, health));

            return new BatteryHealthReport
            {
                HasBattery = true,
                Name = string.IsNullOrEmpty(name) ? "Battery" : name,
                DesignCapacityMwh = designCapacity,
                FullChargeCapacityMwh = fullChargeCapacity,
                CycleCount = cycleCount,
                HealthPercent = health,
                ChargePercent = chargePercent,
            };
        }
        catch
        {
            return new BatteryHealthReport { HasBattery = false };
        }
    });

    private static uint ReadUintProperty(string ns, string className, string propertyName)
    {
        try
        {
            var scope = new ManagementScope(ns);
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery($"SELECT {propertyName} FROM {className}"));
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                using (mo)
                {
                    if (mo[propertyName] is not null)
                        return Convert.ToUInt32(mo[propertyName]);
                }
            }
        }
        catch { /* một số laptop/driver không hỗ trợ class này - trả 0, UI tự báo "không rõ" */ }
        return 0;
    }
}
