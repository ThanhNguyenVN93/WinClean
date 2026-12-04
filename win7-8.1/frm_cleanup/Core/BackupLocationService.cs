using System;
using System.IO;
using System.Linq;

namespace frm_cleanup.Core;

/// <summary>
/// Thư mục gốc sao lưu DÙNG CHUNG cho mọi tính năng sao lưu của WinClean (Driver Backup, System Info Report, ...)
/// thay vì mỗi tính năng tự chọn 1 thư mục gốc riêng lẻ. Được tạo sẵn ngay khi app khởi động.
/// </summary>
public static class BackupLocationService
{
    private const string RootFolderName = "WinClean_Backup";

    private static readonly object CacheLock = new();
    private static (string Path, bool IsSingleDrive)? _cached;

    public static (string Path, bool IsSingleDrive) GetRoot()
    {
        lock (CacheLock)
        {
            if (_cached != null) return _cached.Value;

            string systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";

            var otherDrive = DriveInfo.GetDrives()
                .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
                .FirstOrDefault(d => !string.Equals(d.RootDirectory.FullName, systemRoot, StringComparison.OrdinalIgnoreCase));

            if (otherDrive != null)
            {
                _cached = (Path.Combine(otherDrive.RootDirectory.FullName, RootFolderName), false);
            }
            else
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                _cached = (Path.Combine(docs, RootFolderName), true);
            }

            return _cached.Value;
        }
    }

    public static string DriverBackupFolder => Path.Combine(GetRoot().Path, "DriverBackup");
    public static string SystemInfoReportsFolder => Path.Combine(GetRoot().Path, "SystemInfoReports");

    /// <summary>Tạo sẵn thư mục gốc khi app khởi động. Thư mục con theo từng chức năng chỉ tạo khi user thực sự sao lưu (xem DriverBackupService.ExportDriver, TabSystemInfo export).</summary>
    public static void EnsureCreated()
    {
        try
        {
            Directory.CreateDirectory(GetRoot().Path);
        }
        catch { }
    }
}
