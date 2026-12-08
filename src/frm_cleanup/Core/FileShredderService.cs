using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace frm_cleanup.Core;

public static class FileShredderService
{
    private static readonly HashSet<string> ProtectedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "csrss", "wininit", "winlogon", "smss", "services", "lsass", "explorer",
    };

    private static bool TryUnlockPath(string path, Action<string>? onLine)
    {
        bool closedAny = false;
        int currentPid = Environment.ProcessId;
        foreach (var proc in FileLockService.FindLockingProcesses(path))
        {
            if (proc.Pid == currentPid || ProtectedProcesses.Contains(proc.ProcessName))
                continue;

            if (FileLockService.TryCloseProcess(proc.Pid))
            {
                closedAny = true;
                onLine?.Invoke($"  [Unlock] Đã ngắt tiến trình: {proc.ProcessName} (PID {proc.Pid})");
            }
        }
        if (closedAny) Thread.Sleep(300);
        return closedAny;
    }

    /// <summary>Ghi đè nội dung file bằng dữ liệu ngẫu nhiên nhiều lần rồi xóa — không thể khôi phục bằng công cụ phục hồi dữ liệu thông thường.</summary>
    public static void ShredFile(string path, int passes, Action<string>? onLine = null, CancellationToken token = default)
    {
        try
        {
            ShredFileCore(path, passes, onLine, token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (TryUnlockPath(path, onLine))
            {
                ShredFileCore(path, passes, onLine, token);
                return;
            }
            throw;
        }
    }

    private static void ShredFileCore(string path, int passes, Action<string>? onLine, CancellationToken token)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return;

        info.Attributes = FileAttributes.Normal;
        long length = info.Length;

        if (length > 0)
        {
            using var rng = RandomNumberGenerator.Create();
            var buffer = new byte[Math.Min(length, 1024 * 1024)];

            for (int pass = 1; pass <= passes; pass++)
            {
                token.ThrowIfCancellationRequested();
                onLine?.Invoke($"  Pass {pass}/{passes}: {Path.GetFileName(path)}");
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
                long remaining = length;
                while (remaining > 0)
                {
                    token.ThrowIfCancellationRequested();
                    int chunk = (int)Math.Min(buffer.Length, remaining);
                    rng.GetBytes(buffer, 0, chunk);
                    stream.Write(buffer, 0, chunk);
                    remaining -= chunk;
                }
                stream.Flush();
            }
        }

        File.Delete(path);
    }

    public static void ShredFolder(string path, int passes, Action<string>? onLine = null, CancellationToken token = default)
    {
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            try { ShredFile(file, passes, onLine, token); } catch { }
        }
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (TryUnlockPath(path, onLine))
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    token.ThrowIfCancellationRequested();
                    try { ShredFile(file, passes, onLine, token); } catch { }
                }
                Directory.Delete(path, recursive: true);
                return;
            }
            throw;
        }
    }
}
