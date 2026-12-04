using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading;

namespace frm_cleanup.Core;

public sealed class CheckDiskDriveInfo
{
    public string Letter { get; init; } = "";
    public string Label { get; init; } = "";
    public bool IsSystemDrive { get; init; }
    public string MediaType { get; init; } = "";
}

public static class CheckDiskService
{
    public static System.Collections.Generic.List<CheckDiskDriveInfo> GetDrives()
    {
        string systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
        var list = new System.Collections.Generic.List<CheckDiskDriveInfo>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            string letter = d.Name.TrimEnd('\\');
            list.Add(new CheckDiskDriveInfo
            {
                Letter = letter,
                Label = string.IsNullOrEmpty(d.VolumeLabel) ? "" : d.VolumeLabel,
                IsSystemDrive = string.Equals(d.RootDirectory.FullName, systemRoot, StringComparison.OrdinalIgnoreCase),
                MediaType = GetMediaType(letter),
            });
        }
        return list;
    }

    /// <summary>Phân loại SSD/HDD cho 1 ổ đĩa bằng cách lần theo Logical Disk -> Partition -> Physical Disk -> MSFT_PhysicalDisk.MediaType.</summary>
    private static string GetMediaType(string driveLetter)
    {
        try
        {
            using var logicalToPartition = new ManagementObjectSearcher(
                $"ASSOCIATORS OF {{Win32_LogicalDisk.DeviceID='{driveLetter}'}} WHERE AssocClass=Win32_LogicalDiskToPartition");
            using var partResults = logicalToPartition.Get();
            foreach (ManagementObject partition in partResults)
            {
                using (partition)
                {
                    string partitionId = partition["DeviceID"]?.ToString() ?? "";
                    using var partitionToDisk = new ManagementObjectSearcher(
                        $"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{partitionId}'}} WHERE AssocClass=Win32_DiskDriveToDiskPartition");
                    using var diskResults = partitionToDisk.Get();
                    foreach (ManagementObject disk in diskResults)
                    {
                        using (disk)
                        {
                            int index = Convert.ToInt32(disk["Index"]);
                            using var physicalDisk = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage",
                                $"SELECT MediaType FROM MSFT_PhysicalDisk WHERE DeviceId='{index}'");
                            using var pdResults = physicalDisk.Get();
                            foreach (ManagementObject pd in pdResults)
                            {
                                using (pd)
                                {
                                    ushort mediaType = Convert.ToUInt16(pd["MediaType"]);
                                    return mediaType switch { 3 => "HDD", 4 => "SSD", _ => "" };
                                }
                            }
                        }
                    }
                }
            }
        }
        catch { }
        return "";
    }

    /// <summary>
    /// Chạy chkdsk cho 1 ổ đĩa, đọc output theo từng dòng (callback có thể chạy trên thread nền, caller tự Invoke về UI).
    /// Ổ hệ thống đang khóa (đang chạy Windows) nếu chọn /f sẽ bị chkdsk hỏi lên lịch kiểm tra ở lần khởi động sau —
    /// tự động trả lời "Y" qua StandardInput để không bị treo chờ nhập.
    /// </summary>
    public static int RunCheckDisk(string driveLetter, bool fix, bool scanBadSectors, Action<string> onLine, CancellationToken token)
    {
        string args = scanBadSectors ? $"{driveLetter} /r" : (fix ? $"{driveLetter} /f" : driveLetter);

        var psi = new ProcessStartInfo("chkdsk.exe")
        {
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };

        using var proc = new Process { StartInfo = psi };
        proc.Start();

        try { proc.StandardInput.WriteLine("Y"); proc.StandardInput.Flush(); } catch { }

        proc.OutputDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        while (!proc.WaitForExit(500))
        {
            if (token.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                break;
            }
        }
        proc.WaitForExit();
        return proc.ExitCode;
    }
}
