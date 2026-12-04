using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace frm_cleanup.Core;

public sealed class LockingProcessInfo
{
    public int Pid { get; init; }
    public string ProcessName { get; init; } = "";
    public string ExePath { get; init; } = "";
}

/// <summary>
/// Tìm tiến trình đang khóa 1 file/thư mục, dùng cùng cơ chế Restart Manager mà <see cref="UninstallerService"/>
/// đã dùng để "xóa cưỡng chế" — nhưng ở đây chỉ LIỆT KÊ, không tự đóng/xóa gì, để người dùng tự quyết.
/// </summary>
public static class FileLockService
{
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames,
        uint nApplications, IntPtr rgApplications, uint nServices, string[] rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps, out uint lpdwRebootReasons);

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    // Số file tối đa đăng ký cùng lúc khi quét cả 1 thư mục — tránh quét thư mục khổng lồ làm treo UI lâu.
    private const int MaxFilesToCheck = 2000;

    public static List<LockingProcessInfo> FindLockingProcesses(string path)
    {
        var files = new List<string>();
        try
        {
            if (Directory.Exists(path))
            {
                files.Add(path);
                files.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Take(MaxFilesToCheck));
            }
            else if (File.Exists(path))
            {
                files.Add(path);
            }
        }
        catch { /* không đọc được 1 phần thư mục — vẫn thử với những gì liệt kê được */ }

        if (files.Count == 0) return new List<LockingProcessInfo>();

        try
        {
            if (RmStartSession(out uint session, 0, Guid.NewGuid().ToString("N")[..20]) != 0)
                return new List<LockingProcessInfo>();

            try
            {
                if (RmRegisterResources(session, (uint)files.Count, files.ToArray(), 0, IntPtr.Zero, 0, Array.Empty<string>()) != 0)
                    return new List<LockingProcessInfo>();

                uint pnProcInfo = 0;
                RmGetList(session, out uint needed, ref pnProcInfo, null, out _);
                if (needed == 0) return new List<LockingProcessInfo>();

                var infos = new RM_PROCESS_INFO[needed];
                pnProcInfo = needed;
                if (RmGetList(session, out _, ref pnProcInfo, infos, out _) != 0)
                    return new List<LockingProcessInfo>();

                int currentPid = System.Diagnostics.Process.GetCurrentProcess().Id;
                var result = new List<LockingProcessInfo>();
                for (int i = 0; i < pnProcInfo; i++)
                {
                    int pid = infos[i].Process.dwProcessId;
                    if (pid == currentPid) continue;
                    try
                    {
                        using var proc = Process.GetProcessById(pid);
                        string exePath = "";
                        try { exePath = proc.MainModule?.FileName ?? ""; } catch { /* access denied cho tiến trình hệ thống */ }
                        result.Add(new LockingProcessInfo { Pid = pid, ProcessName = proc.ProcessName, ExePath = exePath });
                    }
                    catch { /* tiến trình đã thoát giữa chừng */ }
                }
                return result;
            }
            finally
            {
                RmEndSession(session);
            }
        }
        catch
        {
            return new List<LockingProcessInfo>();
        }
    }

    public static bool TryCloseProcess(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.Kill();
            proc.WaitForExit(3000);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
