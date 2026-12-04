using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;

namespace frm_cleanup.Core;

public enum DriverCategory { OemLaptop, Chipset, Other }

public sealed class DriverInfo
{
    public string PublishedName { get; init; } = "";
    public string OriginalName { get; init; } = "";
    public string Provider { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string Version { get; init; } = "";
    public DriverCategory Category { get; init; }
}

public static class DriverBackupService
{
    private static readonly string[] ChipsetVendors =
    {
        "intel", "amd", "advanced micro devices", "realtek", "nvidia", "via technologies",
        "qualcomm", "broadcom", "marvell", "asmedia", "synaptics", "elan", "sk hynix", "jmicron",
    };

    private static readonly string[] OemBrands =
    {
        "dell", "hp inc", "hewlett-packard", "hewlett packard", "lenovo", "asustek", "asus",
        "acer", "msi", "micro-star", "gigabyte", "asrock", "samsung", "lg electronics",
        "toshiba", "sony", "huawei", "xiaomi", "framework",
    };

    /// <summary>Quét các driver 3rd-party đã cài qua pnputil (driver store), phân loại theo hãng.</summary>
    public static List<DriverInfo> ScanDrivers()
    {
        var list = new List<DriverInfo>();
        try
        {
            string manufacturer = GetSystemManufacturer();
            string output = RunPnputil("/enum-drivers");

            foreach (var block in SplitBlocks(output))
            {
                var values = ExtractValues(block);
                if (values.Count < 4) continue;

                string published = values[0];
                if (string.IsNullOrWhiteSpace(published) || !published.Contains(".inf", StringComparison.OrdinalIgnoreCase)) continue;

                string original = values[1];
                string provider = values[2];
                string className = values[3];
                string version = values.Count > 5 ? values[5] : "";

                // Driver Microsoft inbox (vd ntprint.inf) vẫn liệt kê trong Driver Store nhưng pnputil từ chối export —
                // bỏ khỏi danh sách để không hiện ra rồi báo lỗi khi sao lưu.
                if (string.Equals(provider, "Microsoft", StringComparison.OrdinalIgnoreCase)) continue;

                list.Add(new DriverInfo
                {
                    PublishedName = published,
                    OriginalName = original,
                    Provider = provider,
                    ClassName = className,
                    Version = version,
                    Category = ClassifyDriver(provider, manufacturer),
                });
            }
        }
        catch { }

        return list.OrderBy(d => d.Category).ThenBy(d => d.Provider).ToList();
    }

    private static DriverCategory ClassifyDriver(string provider, string manufacturer)
    {
        string p = provider.ToLowerInvariant();

        if (!string.IsNullOrWhiteSpace(manufacturer))
        {
            string m = manufacturer.ToLowerInvariant();
            string firstWord = m.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            bool isGenericManufacturer = m.Contains("system manufacturer") || m.Contains("to be filled") || m.Contains("default string");
            if (!isGenericManufacturer && (m.Contains(p) || (firstWord.Length >= 3 && p.Contains(firstWord))))
                return DriverCategory.OemLaptop;
        }
        foreach (var brand in OemBrands)
            if (p.Contains(brand)) return DriverCategory.OemLaptop;

        foreach (var v in ChipsetVendors)
            if (p.Contains(v)) return DriverCategory.Chipset;

        return DriverCategory.Other;
    }

    private static string GetSystemManufacturer()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Manufacturer FROM Win32_ComputerSystem");
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                using (mo)
                {
                    return mo["Manufacturer"]?.ToString()?.Trim() ?? "";
                }
            }
        }
        catch { }
        return "";
    }

    private static IEnumerable<string> SplitBlocks(string output)
    {
        var lines = output.Replace("\r", "").Split('\n');
        var current = new List<string>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                if (current.Count > 0) { yield return string.Join("\n", current); current = new List<string>(); }
            }
            else current.Add(line);
        }
        if (current.Count > 0) yield return string.Join("\n", current);
    }

    private static List<string> ExtractValues(string block)
    {
        var values = new List<string>();
        foreach (var line in block.Split('\n'))
        {
            int idx = line.IndexOf(':');
            if (idx < 0) continue;
            values.Add(line[(idx + 1)..].Trim());
        }
        return values;
    }

    private static string RunPnputil(string args)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo("pnputil.exe")
            {
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            },
        };
        proc.Start();
        var outputTask = proc.StandardOutput.ReadToEndAsync();
        if (!proc.WaitForExit(30000))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
        }
        return outputTask.Result;
    }

    /// <summary>Tên thư mục nhóm driver — luôn ASCII không dấu, an toàn cho pnputil.exe và mọi hệ thống file.</summary>
    public static string CategoryFolderName(DriverCategory c) => c switch
    {
        DriverCategory.OemLaptop => "OEM-Mainboard",
        DriverCategory.Chipset => "Chipset-Components",
        _ => "Other",
    };

    /// <summary>
    /// Tên thư mục riêng cho 1 driver (vd "oem12_netrtwlane") — tránh việc export nhiều driver khác nhau
    /// vào chung 1 thư mục làm file trùng tên (x64, lib, ...) ghi đè lẫn nhau, mất dữ liệu / không restore riêng được.
    /// </summary>
    public static string SanitizeDriverFolderName(DriverInfo d)
    {
        string oem = Path.GetFileNameWithoutExtension(d.PublishedName);
        string orig = Path.GetFileNameWithoutExtension(d.OriginalName);
        string name = string.IsNullOrWhiteSpace(orig) ? oem : $"{oem}_{orig}";
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "driver" : name;
    }

    /// <summary>
    /// Chạy pnputil cho 1 thao tác (export/delete) với timeout cứng — nếu quá hạn sẽ Kill tiến trình để tránh
    /// orphan process giữ khóa Driver Store làm các lệnh pnputil sau bị "hẫng"/xếp hàng chờ vô thời hạn.
    /// </summary>
    private static bool RunPnputilAction(string args, int timeoutMs = 20000)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo("pnputil.exe")
                {
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                },
            };
            proc.Start();
            _ = proc.StandardOutput.ReadToEndAsync();
            _ = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return false;
            }
            return proc.ExitCode == 0;
        }
        catch { return false; }
    }

    /// <summary>Xuất 1 driver package (oemN.inf) ra thư mục đích qua pnputil /export-driver.</summary>
    public static bool ExportDriver(string publishedName, string destFolder)
    {
        try
        {
            Directory.CreateDirectory(destFolder);
        }
        catch { return false; }
        string cleanDest = destFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (cleanDest.Length == 2 && cleanDest[1] == ':') cleanDest += @"\."; // e.g. "D:\." avoids trailing \" escaping quote
        return RunPnputilAction($"/export-driver \"{publishedName}\" \"{cleanDest}\"");
    }

    /// <summary>Thư mục gốc sao lưu driver — nằm trong thư mục sao lưu dùng chung của WinClean (xem BackupLocationService).</summary>
    public static (string Path, bool IsSingleDrive) GetDefaultBackupRoot()
        => (BackupLocationService.DriverBackupFolder, BackupLocationService.GetRoot().IsSingleDrive);

    /// <summary>Gỡ 1 gói driver cũ khỏi Driver Store qua pnputil /delete-driver /uninstall /force.</summary>
    public static bool DeleteDriver(string publishedName)
        => RunPnputilAction($"/delete-driver \"{publishedName}\" /uninstall /force");
}
