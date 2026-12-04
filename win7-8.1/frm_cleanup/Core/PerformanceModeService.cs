using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public enum PowerModeKind { Balanced, HighPerformance, Unknown }

public sealed class PowerPlanInfo
{
    public string Guid { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsActive { get; init; }
}

public static class PerformanceModeService
{
    private const string HighPerfGuid = "8c5e7fce-e8bf-4a96-9799-21f47afe3af3";
    private const string BalancedGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";
    public const string PowerSaverGuid = "a1841308-3541-4fab-bc81-f71556f20b4a";

    private static readonly Regex PlanLineRegex = new(
        @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*\((.+)\)\s*(\*)?\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    /// <summary>Liệt kê mọi Power Plan có trên máy (kể cả plan OEM thêm vào) qua "powercfg /list".</summary>
    public static Task<List<PowerPlanInfo>> GetAllPlansAsync() => Task.Run(() =>
    {
        var result = new List<PowerPlanInfo>();
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", "/list")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
            };
            using var proc = Process.Start(psi);
            if (proc == null) return result;
            string output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(5000);

            foreach (Match m in PlanLineRegex.Matches(output))
            {
                result.Add(new PowerPlanInfo
                {
                    Guid = m.Groups[1].Value,
                    Name = m.Groups[2].Value.Trim(),
                    IsActive = m.Groups[3].Success,
                });
            }
        }
        catch { /* trả về danh sách rỗng, UI tự xử lý */ }
        return result;
    });

    public static Task<bool> SetActiveSchemeAsync(string guid) => Task.Run(() =>
    {
        if (!Guid.TryParse(guid, out var parsed)) return false;
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", $"/setactive {parsed:D}")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
        catch { return false; }
    });

    public static Task<PowerModeKind> GetCurrentModeAsync()
    {
        return Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo("powercfg.exe", "/getactivescheme")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) return PowerModeKind.Unknown;
                string output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(5000);

                if (output.Contains(HighPerfGuid, StringComparison.OrdinalIgnoreCase)) return PowerModeKind.HighPerformance;
                if (output.Contains(BalancedGuid, StringComparison.OrdinalIgnoreCase)) return PowerModeKind.Balanced;
                return PowerModeKind.Unknown;
            }
            catch
            {
                return PowerModeKind.Unknown;
            }
        });
    }

    public static Task<bool> SetModeAsync(PowerModeKind mode)
    {
        string guid = mode == PowerModeKind.HighPerformance ? HighPerfGuid : BalancedGuid;
        return Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo("powercfg.exe", $"/setactive {guid}")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var proc = Process.Start(psi);
                if (proc == null) return false;
                proc.WaitForExit(5000);
                return proc.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        });
    }
}
