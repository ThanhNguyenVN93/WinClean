using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace frm_cleanup.Core;

public sealed class BoostResult
{
    public string GameProcessName { get; init; } = "";
    public int TrimmedProcesses { get; init; }
    public long FreedMb { get; init; }
}

/// <summary>Tự động phát hiện khi có game đang chạy toàn màn hình (không cần người dùng tự bấm "bắt đầu chơi"),
/// rồi tạm hạ độ ưu tiên + dọn RAM các tiến trình nền không cần thiết và chuyển Power Plan sang Hiệu năng cao;
/// tự khôi phục lại y như cũ ngay khi game đóng/thoát toàn màn hình, không cần người dùng làm gì thêm.</summary>
public static class GameBoosterService
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int processId);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("psapi.dll", SetLastError = true)] private static extern bool EmptyWorkingSet(IntPtr hProcess);

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    // Vỏ bọc/launcher và app nền quen thuộc không bao giờ được tính là "game", dù có chạy toàn màn hình
    // (vd trình duyệt full màn hình xem video, IDE, trình chiếu). Danh sách này giữ việc tự nhận diện
    // không bị rườm rà bởi hộp thoại hỏi người dùng "đây có phải game không".
    private static readonly HashSet<string> NonGameProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "WinClean", "chrome", "msedge", "firefox", "brave", "opera",
        "Code", "devenv", "notepad", "notepad++", "mspaint", "ApplicationFrameHost",
        "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost", "TextInputHost",
        "LockApp", "PowerPoint", "WINWORD", "EXCEL", "OUTLOOK", "Teams", "zoom",
        "obs64", "obs32", "ScreenClippingHost", "SnippingTool", "mmc", "taskmgr",
    };

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "csrss", "wininit", "winlogon", "smss", "services", "lsass", "explorer",
        "dwm", "WinClean", "svchost", "MsMpEng", "SecurityHealthService", "RuntimeBroker",
        "audiodg", "spoolsv", "fontdrvhost",
    };

    /// <summary>Tìm tiến trình đang chạy toàn màn hình (cửa sổ foreground phủ kín đúng kích thước màn hình,
    /// không viền) và không nằm trong danh sách app quen thuộc không phải game. Trả về null nếu không có.</summary>
    public static (int Pid, string ProcessName)? DetectFullscreenGame()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return null;
            if (!GetWindowRect(hwnd, out var winRect)) return null;

            IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref mi)) return null;

            bool isFullscreen = winRect.Left <= mi.rcMonitor.Left && winRect.Top <= mi.rcMonitor.Top
                && winRect.Right >= mi.rcMonitor.Right && winRect.Bottom >= mi.rcMonitor.Bottom;
            if (!isFullscreen) return null;

            GetWindowThreadProcessId(hwnd, out int pid);
            if (pid <= 4) return null;

            using var proc = Process.GetProcessById(pid);
            string name = proc.ProcessName;
            if (NonGameProcessNames.Contains(name)) return null;

            return (pid, name);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Hạ độ ưu tiên + dọn RAM các tiến trình nền nặng (không đụng tiến trình hệ thống/bảo vệ và
    /// không đụng chính game), rồi tăng độ ưu tiên của game. Lưu lại priority gốc để khôi phục sau.</summary>
    public static BoostResult ApplyBoost(int gamePid, string gameProcessName, IDictionary<int, ProcessPriorityClass> originalPriorities)
    {
        int trimmed = 0;
        var before = MemoryOptimizerService.GetMemorySnapshot();

        try
        {
            using var gameProc = Process.GetProcessById(gamePid);
            if (!originalPriorities.ContainsKey(gamePid))
                originalPriorities[gamePid] = gameProc.PriorityClass;
            if (gameProc.PriorityClass < ProcessPriorityClass.High)
                gameProc.PriorityClass = ProcessPriorityClass.High;
        }
        catch { }

        Process[] processes;
        try { processes = Process.GetProcesses(); }
        catch { processes = Array.Empty<Process>(); }

        foreach (var proc in processes)
        {
            try
            {
                if (proc.Id == gamePid || proc.Id <= 4) continue;
                if (ProtectedProcessNames.Contains(proc.ProcessName)) continue;

                long workingSetMb = proc.WorkingSet64 / (1024 * 1024);
                if (workingSetMb < 100) continue; // bỏ qua tiến trình nhẹ, không đáng để đụng vào

                if (proc.PriorityClass > ProcessPriorityClass.BelowNormal)
                {
                    if (!originalPriorities.ContainsKey(proc.Id))
                        originalPriorities[proc.Id] = proc.PriorityClass;
                    proc.PriorityClass = ProcessPriorityClass.BelowNormal;
                }
                if (proc.Id > 4 && EmptyWorkingSet(proc.Handle)) trimmed++;
            }
            catch { }
            finally { proc.Dispose(); }
        }

        var after = MemoryOptimizerService.GetMemorySnapshot();
        long freed = Math.Max(0, (long)after.AvailableMb - (long)before.AvailableMb);

        return new BoostResult { GameProcessName = gameProcessName, TrimmedProcesses = trimmed, FreedMb = freed };
    }

    /// <summary>Khôi phục độ ưu tiên gốc của các tiến trình đã bị hạ - best effort, bỏ qua tiến trình đã thoát.</summary>
    public static void RevertBoost(IDictionary<int, ProcessPriorityClass> originalPriorities)
    {
        foreach (var kv in originalPriorities)
        {
            try
            {
                using var proc = Process.GetProcessById(kv.Key);
                proc.PriorityClass = kv.Value;
            }
            catch { }
        }
        originalPriorities.Clear();
    }
}
