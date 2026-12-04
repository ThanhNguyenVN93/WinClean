using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.Json;
using frm_cleanup.UI;

namespace frm_cleanup.Core;

public enum DriveMediaType { Unknown, Hdd, Ssd }

public sealed class RecycleBinItem
{
    public string Name { get; set; } = "";
    public string OriginalLocation { get; set; } = "";
    public string DeletedDate { get; set; } = "";
    public long SizeBytes { get; set; }
    public string ItemPath { get; set; } = "";
}

public sealed class ShadowCopyInfo
{
    public string DeviceObject { get; set; } = "";
    public string VolumeName { get; set; } = "";
    public DateTime CreationTime { get; set; }
}

/// <summary>Khôi phục file đã xóa, ưu tiên theo thứ tự an toàn/khả thi nhất trước:
/// 1) Recycle Bin (còn nguyên data, restore 1-click) 2) Previous Versions qua Volume Shadow Copy (VSS)
/// 3) Dò tìm theo signature trên sector thô (chỉ đáng thử với HDD - SSD có TRIM xóa block vật lý gần như ngay
/// lập tức nên carving thường vô ích, tool sẽ cảnh báo rõ trước khi cho chạy).</summary>
public static class FileUndeleteService
{
    private static (int ExitCode, string Output, string Error) RunPowerShell(string command)
    {
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
        var psi = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var proc = Process.Start(psi)!;
        var errTask = proc.StandardError.ReadToEndAsync();
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        string error = errTask.GetAwaiter().GetResult();
        return (proc.ExitCode, output, error);
    }

    /// <summary>SSD hay HDD, dùng để quyết định có nên cho phép carving sector thô hay không.</summary>
    public static DriveMediaType GetDriveMediaType(string driveLetter)
    {
        string letter = driveLetter.TrimEnd('\\', ':');
        var (exitCode, output, _) = RunPowerShell(
            $"(Get-Partition -DriveLetter {letter} | Get-Disk | Get-PhysicalDisk).MediaType");
        if (exitCode == 0)
        {
            string t = output.Trim();
            if (t.Equals("SSD", StringComparison.OrdinalIgnoreCase)) return DriveMediaType.Ssd;
            if (t.Equals("HDD", StringComparison.OrdinalIgnoreCase)) return DriveMediaType.Hdd;
        }
        return DriveMediaType.Unknown;
    }

    // ===== Recycle Bin (ssfBITBUCKET = 10) =====

    public static List<RecycleBinItem> ListRecycleBinItems(string? driveFilter)
    {
        string filter = string.IsNullOrEmpty(driveFilter) ? "" :
            $" | Where-Object {{ $_.Path -like '{driveFilter!.TrimEnd('\\').Replace("'", "''")}*' }}";
        var (_, output, _) = RunPowerShell(
            "$sh = New-Object -ComObject Shell.Application; $ns = $sh.Namespace(10); " +
            $"$ns.Items(){filter} | ForEach-Object {{ [PSCustomObject]@{{ Name = $_.Name; " +
            "OriginalLocation = $ns.GetDetailsOf($_, 1); DeletedDate = $ns.GetDetailsOf($_, 2); " +
            "SizeBytes = $_.Size; ItemPath = $_.Path }} } | ConvertTo-Json -Compress");

        var result = new List<RecycleBinItem>();
        if (string.IsNullOrWhiteSpace(output)) return result;
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            foreach (var el in root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : Enumerable.Repeat(root, 1))
            {
                result.Add(new RecycleBinItem
                {
                    Name = el.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "",
                    OriginalLocation = el.TryGetProperty("OriginalLocation", out var o) ? o.GetString() ?? "" : "",
                    DeletedDate = el.TryGetProperty("DeletedDate", out var d) ? d.GetString() ?? "" : "",
                    SizeBytes = el.TryGetProperty("SizeBytes", out var s) && s.TryGetInt64(out var sz) ? sz : 0,
                    ItemPath = el.TryGetProperty("ItemPath", out var p) ? p.GetString() ?? "" : "",
                });
            }
        }
        catch { }
        return result;
    }

    public static (bool Success, string Message) RestoreRecycleBinItem(string itemPath)
    {
        string safePath = itemPath.Replace("'", "''");
        var (exitCode, _, error) = RunPowerShell(
            "$sh = New-Object -ComObject Shell.Application; $ns = $sh.Namespace(10); " +
            $"$item = $ns.Items() | Where-Object {{ $_.Path -eq '{safePath}' }}; " +
            "if ($item) { $item.InvokeVerb('Restore') } else { throw 'Không tìm thấy mục trong Recycle Bin.' }");
        if (exitCode == 0 && string.IsNullOrWhiteSpace(error))
            return (true, Strings.T("Đã khôi phục về vị trí gốc.", "Restored to its original location."));
        return (false, string.IsNullOrWhiteSpace(error) ? Strings.T("Khôi phục thất bại.", "Restore failed.") : error);
    }

    // ===== Volume Shadow Copy (Previous Versions) =====

    public static List<ShadowCopyInfo> ListShadowCopies(string driveLetter)
    {
        string volumeName = driveLetter.TrimEnd('\\') + "\\";
        var result = new List<ShadowCopyInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\CIMV2",
                $"SELECT * FROM Win32_ShadowCopy WHERE VolumeName = '{volumeName.Replace("\\", "\\\\")}'");
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                using (mo)
                {
                    DateTime created = default;
                    try
                    {
                        string? wmiDate = mo["InstallDate"]?.ToString();
                        if (!string.IsNullOrEmpty(wmiDate)) created = ManagementDateTimeConverter.ToDateTime(wmiDate);
                    }
                    catch { }
                    result.Add(new ShadowCopyInfo
                    {
                        DeviceObject = mo["DeviceObject"]?.ToString() ?? "",
                        VolumeName = mo["VolumeName"]?.ToString() ?? "",
                        CreationTime = created,
                    });
                }
            }
        }
        catch { }
        return result.OrderByDescending(s => s.CreationTime).ToList();
    }

    /// <summary>Liệt kê file/thư mục trong 1 bản shadow copy tại 1 đường dẫn tương đối (vd "Users\\Foo\\Documents").</summary>
    public static List<(string Name, bool IsDirectory, long SizeBytes, DateTime Modified)> ListShadowCopyFolder(
        ShadowCopyInfo shadow, string relativePath)
    {
        var result = new List<(string, bool, long, DateTime)>();
        string fullPath = CombineShadowPath(shadow, relativePath);
        try
        {
            var dir = new DirectoryInfo(fullPath);
            if (!dir.Exists) return result;
            foreach (var d in dir.GetDirectories()) result.Add((d.Name, true, 0, d.LastWriteTime));
            foreach (var f in dir.GetFiles()) result.Add((f.Name, false, f.Length, f.LastWriteTime));
        }
        catch { }
        return result;
    }

    public static string CombineShadowPath(ShadowCopyInfo shadow, string relativePath) =>
        Path.Combine(shadow.DeviceObject, relativePath.TrimStart('\\'));

    public static void RestoreFromShadowCopy(ShadowCopyInfo shadow, string relativePath, string destinationFolder)
    {
        string sourcePath = CombineShadowPath(shadow, relativePath);
        Directory.CreateDirectory(destinationFolder);
        string destPath = Path.Combine(destinationFolder, Path.GetFileName(relativePath));
        File.Copy(sourcePath, destPath, overwrite: false);
    }
}
