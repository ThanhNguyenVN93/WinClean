using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public readonly record struct MemorySnapshot(
    ulong TotalMb,
    ulong AvailableMb,
    ulong UsedMb,
    uint UsedPercent);

public sealed class ProcessMemoryInfo
{
    public int Pid { get; init; }
    public string ProcessName { get; init; } = "";
    public long WorkingSetMb { get; init; }
    public bool IsProtected { get; init; }
}

public static class MemoryOptimizerService
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    public static MemorySnapshot GetMemorySnapshot()
    {
        var stat = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref stat))
            return new MemorySnapshot(0, 0, 0, 0);

        ulong totalMb = stat.ullTotalPhys / (1024 * 1024);
        ulong availMb = stat.ullAvailPhys / (1024 * 1024);
        ulong usedMb = totalMb > availMb ? totalMb - availMb : 0;
        return new MemorySnapshot(totalMb, availMb, usedMb, stat.dwMemoryLoad);
    }

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "csrss", "wininit", "winlogon", "smss", "services", "lsass", "explorer",
        "dwm", "WinClean",
    };

    /// <summary>Top tiến trình đang chiếm nhiều RAM nhất (gộp theo tên, vì 1 app như Chrome có thể chạy nhiều process).</summary>
    public static List<ProcessMemoryInfo> GetTopProcessesByMemory(int count = 8)
    {
        var grouped = new Dictionary<string, (long Mb, int Pid)>(StringComparer.OrdinalIgnoreCase);
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return new List<ProcessMemoryInfo>();
        }

        foreach (var proc in processes)
        {
            try
            {
                long mb = proc.WorkingSet64 / (1024 * 1024);
                if (grouped.TryGetValue(proc.ProcessName, out var existing))
                    grouped[proc.ProcessName] = (existing.Mb + mb, existing.Pid);
                else
                    grouped[proc.ProcessName] = (mb, proc.Id);
            }
            catch { }
            finally { proc.Dispose(); }
        }

        return grouped
            .OrderByDescending(kv => kv.Value.Mb)
            .Take(count)
            .Select(kv => new ProcessMemoryInfo
            {
                Pid = kv.Value.Pid,
                ProcessName = kv.Key,
                WorkingSetMb = kv.Value.Mb,
                IsProtected = ProtectedProcessNames.Contains(kv.Key),
            })
            .ToList();
    }

    public static Task<(long FreedMb, int TrimmedProcesses)> OptimizeAsync()
    {
        return Task.Run(() =>
        {
            var before = GetMemorySnapshot();
            int trimmed = 0;

            Process[] processes;
            try { processes = Process.GetProcesses(); }
            catch { return (0, 0); }

            foreach (var proc in processes)
            {
                try
                {
                    if (proc.Id > 4 && EmptyWorkingSet(proc.Handle))
                        trimmed++;
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }

            var after = GetMemorySnapshot();
            long freed = (long)after.AvailableMb - (long)before.AvailableMb;
            return (Math.Max(0, freed), trimmed);
        });
    }
}
