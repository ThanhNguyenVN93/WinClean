using System;
using System.Diagnostics;
using System.Text;
using frm_cleanup.UI;

namespace frm_cleanup.Core;

/// <summary>Chống phân mảnh ổ đĩa - không tự viết thuật toán defrag, chỉ gọi thẳng cơ chế chính chủ của
/// Windows: Optimize-Volume (Defrag cho HDD, ReTrim/TRIM cho SSD). Nếu cmdlet này không có (fallback),
/// dùng defrag.exe cổ điển vẫn luôn có sẵn từ Windows XP.</summary>
public static class DiskDefragService
{
    private static (int ExitCode, string Output, string Error) RunPowerShell(string command, int timeoutMs = 0)
    {
        var psi = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{command}\"")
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
        if (timeoutMs > 0)
        {
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(); } catch { }
                return (-1, output, "");
            }
        }
        else
        {
            proc.WaitForExit();
        }
        string error = errTask.GetAwaiter().GetResult();
        return (proc.ExitCode, output, error);
    }

    public static string AnalyzeFragmentation(string driveLetter)
    {
        string letter = driveLetter.TrimEnd('\\', ':');
        var (exitCode, output, error) = RunPowerShell($"Optimize-Volume -DriveLetter {letter} -Analyze -Verbose 4>&1");
        if (exitCode == 0 && !string.IsNullOrWhiteSpace(output)) return output.Trim();

        // Fallback: defrag.exe luôn có sẵn, dùng /A (analyze only)
        var psi = new ProcessStartInfo("defrag.exe", $"{letter}: /A /V")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        using var proc = Process.Start(psi)!;
        string fallbackOutput = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        return string.IsNullOrWhiteSpace(fallbackOutput) ? error : fallbackOutput;
    }

    /// <summary>Chạy tối ưu hoá ổ đĩa: Defrag thật sự cho HDD, chỉ gửi lệnh TRIM cho SSD (an toàn, không
    /// "chống phân mảnh" SSD theo kiểu cũ vì sẽ hại tuổi thọ ổ mà không có lợi ích gì).</summary>
    public static (bool Success, string Output) RunOptimize(string driveLetter, DriveMediaType mediaType, Action<string>? onLine)
    {
        string letter = driveLetter.TrimEnd('\\', ':');
        string verb = mediaType == DriveMediaType.Ssd ? "-ReTrim" : "-Defrag";
        onLine?.Invoke(Strings.T($"Đang chạy Optimize-Volume {verb} cho ổ {letter}:...", $"Running Optimize-Volume {verb} on drive {letter}:..."));

        var (exitCode, output, error) = RunPowerShell($"Optimize-Volume -DriveLetter {letter} {verb} -Verbose 4>&1");
        if (exitCode == 0)
            return (true, string.IsNullOrWhiteSpace(output) ? Strings.T("Hoàn tất.", "Done.") : output.Trim());

        // Fallback: Optimize-Volume không có/lỗi -> dùng defrag.exe cổ điển (luôn có sẵn)
        onLine?.Invoke(Strings.T("Optimize-Volume lỗi, thử fallback bằng defrag.exe...", "Optimize-Volume failed, falling back to defrag.exe..."));
        string legacyArgs = mediaType == DriveMediaType.Ssd ? $"{letter}: /L /V" : $"{letter}: /O /V";
        var psi = new ProcessStartInfo("defrag.exe", legacyArgs)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        try
        {
            using var proc = Process.Start(psi)!;
            string fallbackOutput = proc.StandardOutput.ReadToEnd();
            string fallbackError = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            if (proc.ExitCode == 0) return (true, fallbackOutput.Trim());
            return (false, string.IsNullOrWhiteSpace(fallbackError) ? fallbackOutput : fallbackError);
        }
        catch (Exception ex)
        {
            return (false, $"{error}\n{ex.Message}");
        }
    }
}
