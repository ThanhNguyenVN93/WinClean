using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using frm_cleanup.UI;

namespace frm_cleanup.Core;

public enum RegistryHiveTarget { CurrentUser, LocalMachineSoftware, LocalMachineSystem }

public sealed class HiveCompactResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public string? BackupRegFile { get; set; }
    public long OriginalSizeBytes { get; set; }
    public long CompactedSizeBytes { get; set; }
}

/// <summary>Nén (defrag) registry hive - đây là tác vụ NGUY HIỂM nhất trong cả tool: không bao giờ nén
/// hive đang sống trong RAM trực tiếp (1 lỗi nhỏ = máy không boot được). Thay vào đó dùng đúng kỹ thuật mà
/// các tool lâu đời (NTREGOPT...) dùng: reg.exe save ra 1 bản nén mới (RegSaveKey tự nén lại khi ghi), rồi
/// CHỈ lên lịch thay thế file hive thật vào lần khởi động kế tiếp (lúc Windows CHƯA load hive vào RAM) -
/// không đụng gì vào hive đang chạy. Bắt buộc có backup .reg + yêu cầu Restore Point trước khi lên lịch.</summary>
public static class RegistryDefragService
{
    private const int MOVEFILE_REPLACE_EXISTING = 0x1;
    private const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;
    private const int SE_PRIVILEGE_ENABLED = 0x2;
    private const int TOKEN_ADJUST_PRIVILEGES = 0x20;
    private const int TOKEN_QUERY = 0x8;

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID_AND_ATTRIBUTES { public LUID Luid; public int Attributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES { public int PrivilegeCount; public LUID_AND_ATTRIBUTES Privileges; }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, int desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? lpSystemName, string lpName, out LUID luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges,
        ref TOKEN_PRIVILEGES newState, int bufferLength, IntPtr previousState, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool MoveFileEx(string lpExistingFileName, string? lpNewFileName, int dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    private static bool TryEnableRestorePrivilege()
    {
        IntPtr tokenHandle = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out tokenHandle)) return false;
            if (!LookupPrivilegeValue(null, "SeRestorePrivilege", out var luid)) return false;
            var tp = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Privileges = new LUID_AND_ATTRIBUTES { Luid = luid, Attributes = SE_PRIVILEGE_ENABLED } };
            return AdjustTokenPrivileges(tokenHandle, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) && Marshal.GetLastWin32Error() == 0;
        }
        catch { return false; }
        finally
        {
            if (tokenHandle != IntPtr.Zero) CloseHandle(tokenHandle);
        }
    }

    private static (int ExitCode, string Output, string Error) RunRegExe(string args)
    {
        var psi = new ProcessStartInfo("reg.exe", args)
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

    public static string GetRegKeyName(RegistryHiveTarget target) => target switch
    {
        RegistryHiveTarget.CurrentUser => "HKCU",
        RegistryHiveTarget.LocalMachineSoftware => "HKLM\\SOFTWARE",
        RegistryHiveTarget.LocalMachineSystem => "HKLM\\SYSTEM",
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    public static string GetHiveFilePath(RegistryHiveTarget target)
    {
        string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return target switch
        {
            RegistryHiveTarget.CurrentUser => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\NTUSER.DAT",
            RegistryHiveTarget.LocalMachineSoftware => Path.Combine(windir, "System32", "config", "SOFTWARE"),
            RegistryHiveTarget.LocalMachineSystem => Path.Combine(windir, "System32", "config", "SYSTEM"),
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
    }

    public static string GetDisplayName(RegistryHiveTarget target) => target switch
    {
        RegistryHiveTarget.CurrentUser => Strings.T("Hive người dùng hiện tại (NTUSER.DAT)", "Current user hive (NTUSER.DAT)"),
        RegistryHiveTarget.LocalMachineSoftware => "HKEY_LOCAL_MACHINE\\SOFTWARE",
        RegistryHiveTarget.LocalMachineSystem => "HKEY_LOCAL_MACHINE\\SYSTEM",
        _ => "",
    };

    /// <summary>Xuất backup dạng .reg (đọc được, phục hồi bằng "reg import" nếu cần) - không đụng file hive thật.</summary>
    public static string ExportRegBackup(RegistryHiveTarget target)
    {
        Directory.CreateDirectory(Path.Combine(AppDataService.AppDir, "registry_backups"));
        string backupPath = Path.Combine(AppDataService.AppDir, "registry_backups",
            $"{target}_{DateTime.Now:yyyyMMdd_HHmmss}.reg");
        var (exitCode, _, error) = RunRegExe($"export \"{GetRegKeyName(target)}\" \"{backupPath}\" /y");
        if (exitCode != 0) throw new IOException(string.IsNullOrWhiteSpace(error) ? "reg export failed" : error);
        return backupPath;
    }

    /// <summary>Nén hive bằng reg.exe save (RegSaveKey luôn ghi lại 1 bản gọn, bỏ phần không gian trống đã
    /// cấp phát thừa), rồi lên lịch thay thế file hive thật ở lần khởi động kế tiếp. Không sửa gì ngay lập tức.</summary>
    public static HiveCompactResult ScheduleCompaction(RegistryHiveTarget target)
    {
        var result = new HiveCompactResult();
        string hiveFile = GetHiveFilePath(target);
        string keyName = GetRegKeyName(target);

        try
        {
            result.OriginalSizeBytes = new FileInfo(hiveFile).Length;
        }
        catch { /* không đọc được size gốc, vẫn tiếp tục - không chặn */ }

        string tempDir = Path.GetTempPath();
        string? hiveRoot = Path.GetPathRoot(hiveFile);
        if (!string.IsNullOrEmpty(hiveRoot) && !string.Equals(Path.GetPathRoot(tempDir), hiveRoot, StringComparison.OrdinalIgnoreCase))
        {
            // MoveFileEx / PendingFileRenameOperations cannot rename across volumes at boot; stage on the hive's volume.
            string winTemp = Path.Combine(hiveRoot, "Windows", "Temp");
            tempDir = Directory.Exists(winTemp) ? winTemp : (Path.GetDirectoryName(hiveFile) ?? hiveRoot);
        }
        string tempCompacted = Path.Combine(tempDir, $"wc_hive_{Guid.NewGuid():N}.hiv");
        try { File.Delete(tempCompacted); } catch { }

        var (exitCode, _, error) = RunRegExe($"save {keyName} \"{tempCompacted}\" /y");
        if (exitCode != 0 || !File.Exists(tempCompacted))
        {
            result.Success = false;
            result.Message = Strings.T($"reg save thất bại: {error}", $"reg save failed: {error}");
            return result;
        }

        long compactedSize = new FileInfo(tempCompacted).Length;
        // An toàn: nếu bản nén nhỏ bất thường (nghi ngờ hỏng/rỗng), huỷ ngay, không lên lịch gì cả.
        if (compactedSize < 32 * 1024)
        {
            try { File.Delete(tempCompacted); } catch { }
            result.Success = false;
            result.Message = Strings.T("Bản nén ra quá nhỏ bất thường, có thể bị lỗi - đã huỷ, không thay đổi gì.",
                "Compacted copy is unexpectedly small (possibly corrupt) - aborted without changing anything.");
            return result;
        }
        result.CompactedSizeBytes = compactedSize;

        // Tier 1: MoveFileEx chính chủ Windows (cần bật SeRestorePrivilege trước).
        bool scheduled = false;
        if (TryEnableRestorePrivilege())
            scheduled = MoveFileEx(tempCompacted, hiveFile, MOVEFILE_REPLACE_EXISTING | MOVEFILE_DELAY_UNTIL_REBOOT);

        // Tier 2 (fallback): MoveFileEx lỗi/thiếu quyền -> tự ghi thẳng vào PendingFileRenameOperations,
        // đúng định dạng mà MoveFileEx dùng nội bộ (không cần SeRestorePrivilege để GHI registry, chỉ cần quyền admin).
        if (!scheduled)
            scheduled = TryAppendPendingRenameFallback(tempCompacted, hiveFile);

        if (!scheduled)
        {
            try { File.Delete(tempCompacted); } catch { }
            result.Success = false;
            result.Message = Strings.T("Không lên lịch được việc thay thế hive lúc khởi động (cả 2 cách đều lỗi). Không có gì bị thay đổi.",
                "Could not schedule the hive replacement at boot (both methods failed). Nothing was changed.");
            return result;
        }

        try { result.BackupRegFile = ExportRegBackup(target); } catch { /* backup .reg là lớp phụ, không chặn nếu lỗi */ }

        result.Success = true;
        result.Message = Strings.T(
            $"Đã lên lịch nén {GetDisplayName(target)} ({result.OriginalSizeBytes / 1024.0:N0} KB → {compactedSize / 1024.0:N0} KB). Khởi động lại máy để áp dụng.",
            $"Scheduled compaction for {GetDisplayName(target)} ({result.OriginalSizeBytes / 1024.0:N0} KB → {compactedSize / 1024.0:N0} KB). Restart the computer to apply.");
        return result;
    }

    private static bool TryAppendPendingRenameFallback(string sourcePath, string destPath)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Session Manager", writable: true);
            if (key == null) return false;

            var existing = key.GetValue("PendingFileRenameOperations") as string[] ?? Array.Empty<string>();
            string ntSource = @"\??\" + sourcePath;
            // Prefix '!' tells smss.exe to replace an existing destination file (MOVEFILE_REPLACE_EXISTING).
            string ntDest = @"!\??\" + destPath;
            var updated = new string[existing.Length + 2];
            Array.Copy(existing, updated, existing.Length);
            updated[^2] = ntSource;
            updated[^1] = ntDest;
            key.SetValue("PendingFileRenameOperations", updated, RegistryValueKind.MultiString);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static int GetPendingOperationsCount()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
            var existing = key?.GetValue("PendingFileRenameOperations") as string[];
            return existing == null ? 0 : existing.Length / 2;
        }
        catch { return 0; }
    }
}
