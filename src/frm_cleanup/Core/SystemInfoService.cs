using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;

namespace frm_cleanup.Core;

public static class SystemInfoService
{
    public static List<(string Name, string Value)> GetOverview()
    {
        var rows = new List<(string, string)>();
        try
        {
            using var os = new ManagementObjectSearcher("SELECT Caption, Version FROM Win32_OperatingSystem");
            foreach (ManagementObject mo in os.Get())
                rows.Add(("OS", $"{mo["Caption"]} ({mo["Version"]})"));
        }
        catch { }

        try
        {
            using var cpu = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
            foreach (ManagementObject mo in cpu.Get())
                rows.Add(("CPU", mo["Name"]?.ToString()?.Trim() ?? ""));
        }
        catch { }

        try
        {
            using var mem = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize FROM Win32_OperatingSystem");
            foreach (ManagementObject mo in mem.Get())
            {
                ulong kb = (ulong)mo["TotalVisibleMemorySize"];
                rows.Add(("RAM", $"{kb / 1024} MB"));
            }
        }
        catch { }

        try
        {
            using var board = new ManagementObjectSearcher("SELECT Product, Manufacturer FROM Win32_BaseBoard");
            foreach (ManagementObject mo in board.Get())
                rows.Add(("Mainboard", $"{mo["Manufacturer"]} {mo["Product"]}".Trim()));
        }
        catch { }

        try
        {
            using var gpu = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (ManagementObject mo in gpu.Get())
                rows.Add(("GPU", mo["Name"]?.ToString() ?? ""));
        }
        catch { }

        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
                rows.Add(($"Drive {drive.Name}", $"{drive.VolumeLabel} ({FormatGb(drive.TotalSize)}, free {FormatGb(drive.TotalFreeSpace)})"));
        }
        catch { }

        return rows;
    }

    public static List<(string Name, string Value)> GetOperatingSystem()
    {
        var rows = new List<(string, string)>();
        try
        {
            using var os = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber, OSArchitecture, InstallDate, SerialNumber, RegisteredUser, WindowsDirectory, SystemDirectory FROM Win32_OperatingSystem");
            foreach (ManagementObject mo in os.Get())
            {
                rows.Add(("Caption", mo["Caption"]?.ToString() ?? ""));
                rows.Add(("Version", mo["Version"]?.ToString() ?? ""));
                rows.Add(("Build Number", mo["BuildNumber"]?.ToString() ?? ""));
                rows.Add(("Architecture", mo["OSArchitecture"]?.ToString() ?? ""));
                rows.Add(("Install Date", ParseWmiDate(mo["InstallDate"]?.ToString())));
                rows.Add(("Registered User", mo["RegisteredUser"]?.ToString() ?? ""));
                rows.Add(("Windows Directory", mo["WindowsDirectory"]?.ToString() ?? ""));
                rows.Add(("System Directory", mo["SystemDirectory"]?.ToString() ?? ""));
            }
        }
        catch { }

        rows.Add(("Machine Name", Environment.MachineName));
        rows.Add(("User Name", Environment.UserName));
        rows.Add(("Uptime", FormatUptime(Environment.TickCount64)));
        return rows;
    }

    public static List<(string Name, string Value)> GetSystemDevices()
    {
        var rows = new List<(string, string)>();
        try
        {
            using var board = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (ManagementObject mo in board.Get())
            {
                rows.Add(("Motherboard Manufacturer", mo["Manufacturer"]?.ToString() ?? ""));
                rows.Add(("Motherboard Product", mo["Product"]?.ToString() ?? ""));
            }
        }
        catch { }

        try
        {
            using var bios = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion, Manufacturer, ReleaseDate FROM Win32_BIOS");
            foreach (ManagementObject mo in bios.Get())
            {
                rows.Add(("BIOS Manufacturer", mo["Manufacturer"]?.ToString() ?? ""));
                rows.Add(("BIOS Version", mo["SMBIOSBIOSVersion"]?.ToString() ?? ""));
                rows.Add(("BIOS Release Date", ParseWmiDate(mo["ReleaseDate"]?.ToString())));
            }
        }
        catch { }

        try
        {
            using var cpu = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, SocketDesignation FROM Win32_Processor");
            foreach (ManagementObject mo in cpu.Get())
            {
                rows.Add(("CPU Name", mo["Name"]?.ToString()?.Trim() ?? ""));
                rows.Add(("CPU Socket", mo["SocketDesignation"]?.ToString() ?? ""));
                rows.Add(("Cores / Logical", $"{mo["NumberOfCores"]} / {mo["NumberOfLogicalProcessors"]}"));
                rows.Add(("Max Clock Speed", $"{mo["MaxClockSpeed"]} MHz"));
                rows.Add(("L2 Cache", $"{mo["L2CacheSize"]} KB"));
                rows.Add(("L3 Cache", $"{mo["L3CacheSize"]} KB"));
            }
        }
        catch { }

        return rows;
    }

    public static List<(string Name, long WorkingSet, string Path)> GetProcessList()
    {
        var list = new List<(string, long, string)>();
        Process[] processes;
        try { processes = Process.GetProcesses(); }
        catch { return list; }

        foreach (var p in processes)
        {
            try
            {
                string path = "";
                try { path = p.MainModule?.FileName ?? ""; } catch { }
                list.Add((p.ProcessName, p.WorkingSet64, path));
            }
            catch { }
            finally { p.Dispose(); }
        }
        return list.OrderByDescending(x => x.Item2).ToList();
    }

    public static List<(string Name, string Value)> GetMemorySummary()
    {
        var rows = new List<(string, string)>();
        try
        {
            using var mem = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory, TotalVirtualMemorySize, FreeVirtualMemory FROM Win32_OperatingSystem");
            foreach (ManagementObject mo in mem.Get())
            {
                ulong totalKb = (ulong)mo["TotalVisibleMemorySize"];
                ulong freeKb = (ulong)mo["FreePhysicalMemory"];
                ulong totalVKb = (ulong)mo["TotalVirtualMemorySize"];
                ulong freeVKb = (ulong)mo["FreeVirtualMemory"];
                rows.Add(("Physical Memory", $"{totalKb / 1024} MB"));
                rows.Add(("Free Memory", $"{freeKb / 1024} MB"));
                rows.Add(("Used Memory", $"{(totalKb - freeKb) / 1024} MB"));
                rows.Add(("Virtual Memory", $"{totalVKb / 1024} MB"));
                rows.Add(("Free Virtual Memory", $"{freeVKb / 1024} MB"));
            }
        }
        catch { }
        return rows;
    }

    public static List<string> GetDriveNames()
        => DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => $"{d.Name} ({d.VolumeLabel})").ToList();

    public static List<(string Name, string Value)> GetDriveInfo(string driveLetter)
    {
        var rows = new List<(string, string)>();
        try
        {
            var drive = new DriveInfo(driveLetter);
            if (!drive.IsReady) return rows;

            rows.Add(("Disk Letter", drive.Name));
            rows.Add(("Device Type", drive.DriveType.ToString()));
            rows.Add(("File System", drive.DriveFormat));
            rows.Add(("Volume Label", drive.VolumeLabel));
            rows.Add(("Total Bytes", $"{drive.TotalSize:N0} B ({FormatGb(drive.TotalSize)})"));
            rows.Add(("Free Bytes", $"{drive.AvailableFreeSpace:N0} B ({FormatGb(drive.AvailableFreeSpace)})"));
            rows.Add(("Used Bytes", $"{drive.TotalSize - drive.AvailableFreeSpace:N0} B ({FormatGb(drive.TotalSize - drive.AvailableFreeSpace)})"));
        }
        catch { }
        return rows;
    }

    public static List<(string Name, string Value)> GetDisplay()
    {
        var rows = new List<(string, string)>();
        try
        {
            using var gpu = new ManagementObjectSearcher("SELECT Name, AdapterRAM, DriverVersion, DriverDate, VideoProcessor FROM Win32_VideoController");
            foreach (ManagementObject mo in gpu.Get())
            {
                rows.Add(("Video Adapter", mo["Name"]?.ToString() ?? ""));
                rows.Add(("Video Processor", mo["VideoProcessor"]?.ToString() ?? ""));
                if (mo["AdapterRAM"] != null)
                    rows.Add(("Adapter RAM", FormatGb(Convert.ToInt64(mo["AdapterRAM"]))));
                rows.Add(("Driver Version", mo["DriverVersion"]?.ToString() ?? ""));
                rows.Add(("Driver Date", ParseWmiDate(mo["DriverDate"]?.ToString())));
            }
        }
        catch { }

        try
        {
            using var mon = new ManagementObjectSearcher("SELECT Name, ScreenWidth, ScreenHeight FROM Win32_DesktopMonitor");
            foreach (ManagementObject mo in mon.Get())
                rows.Add(("Monitor", $"{mo["Name"]} ({mo["ScreenWidth"]}x{mo["ScreenHeight"]})"));
        }
        catch { }

        return rows;
    }

    public static List<string> GetNetworkAdapterNames()
    {
        var list = new List<string>();
        try
        {
            using var nic = new ManagementObjectSearcher("SELECT Description FROM Win32_NetworkAdapter WHERE NetConnectionStatus = 2");
            foreach (ManagementObject mo in nic.Get())
                list.Add(mo["Description"]?.ToString() ?? "");
        }
        catch { }
        return list;
    }

    public static List<(string Name, string Value)> GetNetworkAdapterInfo(string description)
    {
        var rows = new List<(string, string)>();
        try
        {
            using var nic = new ManagementObjectSearcher($"SELECT MACAddress, Speed, AdapterType FROM Win32_NetworkAdapter WHERE Description = '{description.Replace("'", "''")}'");
            foreach (ManagementObject mo in nic.Get())
            {
                rows.Add(("Adapter", description));
                rows.Add(("MAC Address", mo["MACAddress"]?.ToString() ?? ""));
                rows.Add(("Adapter Type", mo["AdapterType"]?.ToString() ?? ""));
                if (mo["Speed"] != null && ulong.TryParse(mo["Speed"].ToString(), out ulong speed))
                    rows.Add(("Connection Speed", $"{speed / 1_000_000} Mbps"));
            }
        }
        catch { }

        try
        {
            using var cfg = new ManagementObjectSearcher($"SELECT IPAddress, IPSubnet, DefaultIPGateway, DNSServerSearchOrder FROM Win32_NetworkAdapterConfiguration WHERE Description = '{description.Replace("'", "''")}' AND IPEnabled = TRUE");
            foreach (ManagementObject mo in cfg.Get())
            {
                if (mo["IPAddress"] is string[] ips) rows.Add(("IP Address", string.Join(", ", ips)));
                if (mo["DefaultIPGateway"] is string[] gws) rows.Add(("Gateway", string.Join(", ", gws)));
                if (mo["DNSServerSearchOrder"] is string[] dns) rows.Add(("DNS", string.Join(", ", dns)));
            }
        }
        catch { }

        return rows;
    }

    public static List<(string Name, string Value)> GetOtherDevices()
    {
        var rows = new List<(string, string)>();
        try
        {
            using var sound = new ManagementObjectSearcher("SELECT Name, Manufacturer FROM Win32_SoundDevice");
            foreach (ManagementObject mo in sound.Get())
                rows.Add(("Audio Device", $"{mo["Name"]} ({mo["Manufacturer"]})"));
        }
        catch { }

        try
        {
            using var kb = new ManagementObjectSearcher("SELECT Name FROM Win32_Keyboard");
            foreach (ManagementObject mo in kb.Get())
                rows.Add(("Keyboard", mo["Name"]?.ToString() ?? ""));
        }
        catch { }

        try
        {
            using var mouse = new ManagementObjectSearcher("SELECT Name FROM Win32_PointingDevice");
            foreach (ManagementObject mo in mouse.Get())
                rows.Add(("Pointing Device", mo["Name"]?.ToString() ?? ""));
        }
        catch { }

        return rows;
    }

    private static string ParseWmiDate(string? wmiDate)
    {
        if (string.IsNullOrEmpty(wmiDate) || wmiDate.Length < 8) return "";
        try
        {
            string y = wmiDate[..4], m = wmiDate[4..6], d = wmiDate[6..8];
            return $"{y}-{m}-{d}";
        }
        catch { return wmiDate; }
    }

    private static string FormatUptime(long ms)
    {
        var ts = TimeSpan.FromMilliseconds(ms);
        return $"{ts.Days}d {ts.Hours}h {ts.Minutes}m";
    }

    private static string FormatGb(long bytes) => $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";

    /// <summary>Thư mục gốc lưu báo cáo — nằm trong thư mục sao lưu dùng chung của WinClean (xem BackupLocationService).</summary>
    public static (string Path, bool IsSingleDrive) GetDefaultReportRoot()
        => (BackupLocationService.SystemInfoReportsFolder, BackupLocationService.GetRoot().IsSingleDrive);

    /// <summary>Gom toàn bộ thông tin hệ thống thành 1 báo cáo text dễ đọc để sao lưu/gửi đi.</summary>
    public static string BuildFullReport()
    {
        var sb = new System.Text.StringBuilder();
        void Section(string title, List<(string Name, string Value)> rows)
        {
            sb.AppendLine($"=== {title} ===");
            foreach (var r in rows) sb.AppendLine($"{r.Name}: {r.Value}");
            sb.AppendLine();
        }

        sb.AppendLine("WINCLEAN - SYSTEM INFORMATION REPORT");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine();

        Section("OVERVIEW", GetOverview());
        Section("OPERATING SYSTEM", GetOperatingSystem());
        Section("SYSTEM DEVICES", GetSystemDevices());
        Section("MEMORY", GetMemorySummary());

        foreach (var name in GetDriveNames())
        {
            string letter = name.Split(' ')[0];
            Section($"DRIVE {letter}", GetDriveInfo(letter));
        }

        Section("DISPLAY", GetDisplay());

        foreach (var adapter in GetNetworkAdapterNames())
            Section($"NETWORK - {adapter}", GetNetworkAdapterInfo(adapter));

        Section("OTHER DEVICES", GetOtherDevices());

        sb.AppendLine("TOP 15 PROCESSES BY MEMORY");
        sb.AppendLine("--------------------------");
        foreach (var p in GetProcessList().Take(15))
            sb.AppendLine($"{p.Name,-28} {p.WorkingSet / (1024 * 1024),8} MB   {p.Path}");

        return sb.ToString();
    }
}
