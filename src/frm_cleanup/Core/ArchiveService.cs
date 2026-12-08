using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public static class ArchiveService
{
    private static readonly object _extractLock = new();

    public static string? Get7ZipPath()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "Tools", "7z.exe"),
            Path.Combine(baseDir, "Tools", "7za.exe"),
            Path.Combine(baseDir, "7z.exe"),
            Path.Combine(baseDir, "7za.exe"),
            @"C:\Program Files\7-Zip\7z.exe",
            @"C:\Program Files (x86)\7-Zip\7z.exe",
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path)) return path;
        }

        // Check PATH
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                foreach (var exe in new[] { "7z.exe", "7za.exe" })
                {
                    string full = Path.Combine(dir.Trim(), exe);
                    if (File.Exists(full)) return full;
                }
            }
        }

        return EnsureEmbedded7Zip();
    }

    private static string? EnsureEmbedded7Zip()
    {
        try
        {
            lock (_extractLock)
            {
                string toolsDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WinClean",
                    "Tools");
                Directory.CreateDirectory(toolsDir);

                string exePath = Path.Combine(toolsDir, "7z.exe");
                string dllPath = Path.Combine(toolsDir, "7z.dll");

                var asm = Assembly.GetExecutingAssembly();
                ExtractResourceIfNeeded(asm, "frm_cleanup.Tools.7z.exe", exePath);
                ExtractResourceIfNeeded(asm, "frm_cleanup.Tools.7z.dll", dllPath);

                return File.Exists(exePath) ? exePath : null;
            }
        }
        catch
        {
            return null;
        }
    }

    private static void ExtractResourceIfNeeded(Assembly asm, string resourceName, string destPath)
    {
        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream == null) return;

        if (File.Exists(destPath) && new FileInfo(destPath).Length == stream.Length)
            return;

        using var fs = File.Create(destPath);
        stream.CopyTo(fs);
    }

    public static bool Is7ZipAvailable() => Get7ZipPath() != null;

    public static Task<(bool Success, string Message)> CompressAsync(
        IEnumerable<string> inputs,
        string outputArchive,
        string format = "7z",
        int level = 5,
        string? password = null,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        var inputList = inputs.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (inputList.Count == 0)
            return Task.FromResult((false, "Không có tệp hoặc thư mục hợp lệ để nén."));

        string? sevenZip = Get7ZipPath();
        if (sevenZip == null)
        {
            if (format.Equals("zip", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(password))
                return CompressWithBuiltInZipAsync(inputList, outputArchive, level, log, ct);

            return Task.FromResult((false, "Không tìm thấy 7-Zip. Hãy cài 7-Zip, chép 7za.exe vào thư mục Tools, hoặc chọn định dạng .zip (không mật khẩu) để dùng nhân nén tích hợp."));
        }

        string? outDir = Path.GetDirectoryName(outputArchive);
        if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            Directory.CreateDirectory(outDir);

        var args = new List<string>
        {
            "a",
            $"-t{format}",
            $"-mx={level}",
            "-y"
        };

        if (!string.IsNullOrEmpty(password))
            args.Add($"-p{password}");

        args.Add($"\"{outputArchive}\"");
        foreach (var item in inputList)
            args.Add($"\"{item}\"");

        return Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct);
    }

    public static Task<(bool Success, string Message)> ExtractAsync(
        string archivePath,
        string outputDir,
        string? password = null,
        bool overwrite = true,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
            return Task.FromResult((false, "Tệp nén không tồn tại."));

        string? sevenZip = Get7ZipPath();
        if (sevenZip == null)
        {
            if (Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(password))
                return ExtractWithBuiltInZipAsync(archivePath, outputDir, overwrite, log, ct);

            return Task.FromResult((false, "Không tìm thấy 7-Zip. Hãy cài 7-Zip hoặc chép 7za.exe vào thư mục Tools để giải nén định dạng này."));
        }

        if (!Directory.Exists(outputDir))
            Directory.CreateDirectory(outputDir);

        var args = new List<string>
        {
            "x",
            $"\"{archivePath}\"",
            $"-o\"{outputDir}\"",
            overwrite ? "-aoa" : "-aos",
            "-y"
        };

        if (!string.IsNullOrEmpty(password))
            args.Add($"-p{password}");

        return Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct);
    }

    public static Task<(bool Success, string Message)> TestArchiveAsync(
        string archivePath,
        string? password = null,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
            return Task.FromResult((false, "Tệp nén không tồn tại."));

        string? sevenZip = Get7ZipPath();
        if (sevenZip == null)
        {
            if (Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(password))
                return TestWithBuiltInZipAsync(archivePath, log, ct);

            return Task.FromResult((false, "Không tìm thấy 7-Zip để kiểm tra tệp nén."));
        }

        var args = new List<string>
        {
            "t",
            $"\"{archivePath}\"",
            "-y"
        };

        if (!string.IsNullOrEmpty(password))
            args.Add($"-p{password}");

        return Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct);
    }

    public static Task<(bool Success, string Message)> ListArchiveAsync(
        string archivePath,
        string? password = null,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
            return Task.FromResult((false, "Tệp nén không tồn tại."));

        string? sevenZip = Get7ZipPath();
        if (sevenZip == null)
        {
            if (Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(password))
                return ListWithBuiltInZipAsync(archivePath, log, ct);

            return Task.FromResult((false, "Không tìm thấy 7-Zip để xem nội dung tệp nén."));
        }

        var args = new List<string>
        {
            "l",
            $"\"{archivePath}\"",
            "-y"
        };

        if (!string.IsNullOrEmpty(password))
            args.Add($"-p{password}");

        return Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct);
    }

    private static async Task<(bool Success, string Message)> Run7ZipAsync(
        string exePath,
        string arguments,
        IProgress<string>? log,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) log?.Report(e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) log?.Report("[ERR] " + e.Data);
        };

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
            return (false, "Đã hủy thao tác.");
        }

        return proc.ExitCode == 0
            ? (true, "Hoàn tất thành công.")
            : (false, $"7-Zip thoát với mã lỗi {proc.ExitCode}.");
    }

    private static Task<(bool Success, string Message)> CompressWithBuiltInZipAsync(
        List<string> inputs,
        string outputArchive,
        int level,
        IProgress<string>? log,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            try
            {
                string? outDir = Path.GetDirectoryName(outputArchive);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                    Directory.CreateDirectory(outDir);

                if (File.Exists(outputArchive))
                    File.Delete(outputArchive);

                var compLevel = level switch
                {
                    0 => CompressionLevel.NoCompression,
                    <= 3 => CompressionLevel.Fastest,
                    >= 7 => CompressionLevel.SmallestSize,
                    _ => CompressionLevel.Optimal
                };

                log?.Report("Đang nén bằng nhân .NET ZipFile (không cần 7-Zip)...");
                using var archive = ZipFile.Open(outputArchive, ZipArchiveMode.Create);
                foreach (var item in inputs)
                {
                    ct.ThrowIfCancellationRequested();
                    if (File.Exists(item))
                    {
                        archive.CreateEntryFromFile(item, Path.GetFileName(item), compLevel);
                        log?.Report("+ " + Path.GetFileName(item));
                    }
                    else if (Directory.Exists(item))
                    {
                        string rootName = new DirectoryInfo(item).Name;
                        foreach (var file in Directory.EnumerateFiles(item, "*", SearchOption.AllDirectories))
                        {
                            ct.ThrowIfCancellationRequested();
                            string rel = Path.Combine(rootName, Path.GetRelativePath(item, file));
                            archive.CreateEntryFromFile(file, rel, compLevel);
                            log?.Report("+ " + rel);
                        }
                    }
                }
                return (true, "Hoàn tất thành công (ZipFile tích hợp).");
            }
            catch (OperationCanceledException)
            {
                return (false, "Đã hủy thao tác.");
            }
            catch (Exception ex)
            {
                return (false, "Lỗi nén Zip: " + ex.Message);
            }
        }, ct);
    }

    private static Task<(bool Success, string Message)> ExtractWithBuiltInZipAsync(
        string archivePath,
        string outputDir,
        bool overwrite,
        IProgress<string>? log,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(outputDir))
                    Directory.CreateDirectory(outputDir);

                log?.Report("Đang giải nén bằng nhân .NET ZipFile (không cần 7-Zip)...");
                using var archive = ZipFile.OpenRead(archivePath);
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    string destPath = Path.GetFullPath(Path.Combine(outputDir, entry.FullName));
                    if (!destPath.StartsWith(Path.GetFullPath(outputDir), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(destPath);
                        continue;
                    }

                    string? dir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                    if (overwrite || !File.Exists(destPath))
                    {
                        entry.ExtractToFile(destPath, overwrite);
                        log?.Report("- " + entry.FullName);
                    }
                }
                return (true, "Hoàn tất thành công (ZipFile tích hợp).");
            }
            catch (OperationCanceledException)
            {
                return (false, "Đã hủy thao tác.");
            }
            catch (Exception ex)
            {
                return (false, "Lỗi giải nén Zip: " + ex.Message);
            }
        }, ct);
    }

    private static Task<(bool Success, string Message)> TestWithBuiltInZipAsync(
        string archivePath,
        IProgress<string>? log,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            try
            {
                log?.Report("Đang kiểm tra tệp bằng nhân .NET ZipFile...");
                using var archive = ZipFile.OpenRead(archivePath);
                int count = 0;
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    using var stream = entry.Open();
                    stream.CopyTo(Stream.Null);
                    count++;
                }
                return (true, $"Kiểm tra hoàn tất: {count} mục hợp lệ.");
            }
            catch (OperationCanceledException)
            {
                return (false, "Đã hủy thao tác.");
            }
            catch (Exception ex)
            {
                return (false, "Lỗi kiểm tra Zip: " + ex.Message);
            }
        }, ct);
    }

    private static Task<(bool Success, string Message)> ListWithBuiltInZipAsync(
        string archivePath,
        IProgress<string>? log,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            try
            {
                log?.Report("Đang đọc danh sách bằng nhân .NET ZipFile...");
                using var archive = ZipFile.OpenRead(archivePath);
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    log?.Report($"{entry.LastWriteTime:yyyy-MM-dd HH:mm}  {entry.Length,12:N0}  {entry.FullName}");
                }
                return (true, $"Tổng cộng {archive.Entries.Count} mục.");
            }
            catch (OperationCanceledException)
            {
                return (false, "Đã hủy thao tác.");
            }
            catch (Exception ex)
            {
                return (false, "Lỗi đọc danh sách Zip: " + ex.Message);
            }
        }, ct);
    }
}
