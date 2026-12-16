using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public static class DefenderScanner
{
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse",
        ".wsf", ".wsh", ".msi", ".msp", ".scr", ".reg", ".hta", ".com",
        ".pif", ".lnk", ".dll", ".cpl"
    };

    public static bool IsDangerousExecutable(string fileName)
    {
        string ext = Path.GetExtension(fileName);
        return !string.IsNullOrEmpty(ext) && DangerousExtensions.Contains(ext);
    }

    public static string? GetMpCmdRunPath()
    {
        string direct = @"C:\Program Files\Windows Defender\MpCmdRun.exe";
        if (File.Exists(direct)) return direct;

        string platformRoot = @"C:\ProgramData\Microsoft\Windows Defender\Platform";
        if (Directory.Exists(platformRoot))
        {
            try
            {
                var latest = Directory.GetDirectories(platformRoot)
                    .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                    .Select(d => Path.Combine(d, "MpCmdRun.exe"))
                    .FirstOrDefault(File.Exists);
                if (!string.IsNullOrEmpty(latest)) return latest;
            }
            catch { }
        }
        return null;
    }

    public static async Task<(bool Available, bool IsClean, string Message)> ScanFileAsync(
        string filePath,
        CancellationToken ct = default)
    {
        if (!File.Exists(filePath) && !Directory.Exists(filePath))
            return (false, false, "Đường dẫn không tồn tại.");

        string? mpCmd = GetMpCmdRunPath();
        if (mpCmd == null)
            return (false, true, "Không tìm thấy Windows Defender (MpCmdRun.exe) trên máy.");

        var psi = new ProcessStartInfo
        {
            FileName = mpCmd,
            Arguments = $"-Scan -ScanType 3 -File \"{filePath}\" -DisableRemediation",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        var sb = new StringBuilder();
        using var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) sb.AppendLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) sb.AppendLine(e.Data); };

        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        try
        {
            await proc.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return (true, false, "Đã hủy quét virus.");
        }

        string output = sb.ToString().Trim();
        if (proc.ExitCode == 0)
            return (true, true, string.IsNullOrEmpty(output) ? "Windows Defender: Không phát hiện mối đe dọa." : output);

        if (proc.ExitCode == 2)
            return (true, false, "⚠ Windows Defender phát hiện mối đe dọa tiềm ẩn!\n" + output);

        return (true, false, $"MpCmdRun kết thúc với mã {proc.ExitCode}.\n{output}");
    }
}
