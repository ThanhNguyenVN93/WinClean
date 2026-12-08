using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace frm_cleanup.Core;

public sealed class ProcessRowInfo
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public long WorkingSetBytes { get; init; }
    public double CpuPercent { get; init; }
    public bool IsCritical { get; init; }
}

public static class ProcessManagerService
{
    private static readonly HashSet<string> CriticalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
        "svchost", "explorer", "dwm", "fontdrvhost", "WinClean",
    };

    /// <summary>Lấy danh sách tiến trình kèm % CPU, tính bằng cách lấy mẫu CPU time 2 lần cách nhau ~500ms (giống Task Manager).
    /// Chạy đồng bộ (Thread.Sleep) vì phải quét MainModule.FileName của từng tiến trình, có thể chậm — gọi qua Task.Run để không treo UI.</summary>
    public static List<ProcessRowInfo> GetProcessesWithCpu()
    {
        Process[] processes;
        try { processes = Process.GetProcesses(); }
        catch { return new List<ProcessRowInfo>(); }
        var start = new Dictionary<int, TimeSpan>();
        foreach (var p in processes)
        {
            try { start[p.Id] = p.TotalProcessorTime; } catch { }
        }
        var sw = Stopwatch.StartNew();
        Thread.Sleep(500);
        double elapsedMs = sw.Elapsed.TotalMilliseconds;
        int cpuCount = Environment.ProcessorCount;

        var list = new List<ProcessRowInfo>();
        foreach (var p in processes)
        {
            try
            {
                double cpuPercent = 0;
                if (start.TryGetValue(p.Id, out var startCpu))
                {
                    var deltaMs = (p.TotalProcessorTime - startCpu).TotalMilliseconds;
                    cpuPercent = Math.Max(0, deltaMs / (elapsedMs * cpuCount) * 100.0);
                }

                string path = "";
                try { path = p.MainModule?.FileName ?? ""; } catch { }

                list.Add(new ProcessRowInfo
                {
                    Id = p.Id,
                    Name = p.ProcessName,
                    Path = path,
                    WorkingSetBytes = p.WorkingSet64,
                    CpuPercent = Math.Round(cpuPercent, 1),
                    IsCritical = CriticalNames.Contains(p.ProcessName),
                });
            }
            catch { }
            finally { p.Dispose(); }
        }
        return list.OrderByDescending(x => x.WorkingSetBytes).ToList();
    }

    public static void KillProcess(int id)
    {
        using var p = Process.GetProcessById(id);
        p.Kill();
    }
}
