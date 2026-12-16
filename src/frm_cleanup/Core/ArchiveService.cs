using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class ArchiveEntry
{
    public string FullPath { get; init; } = "";
    public string Name => Path.GetFileName(FullPath.TrimEnd('/', '\\'));
    public bool IsDirectory { get; init; }
    public long Size { get; init; }
    public long PackedSize { get; init; }
    public DateTime? Modified { get; init; }
    public string Attributes { get; init; } = "";
    public string Crc { get; init; } = "";
    public string Method { get; init; } = "";
    public bool Encrypted { get; init; }
}

public sealed class ArchiveInspectResult
{
    public bool Success { get; init; }
    public bool NeedsPassword { get; init; }
    public string Message { get; init; } = "";
    public List<ArchiveEntry> Entries { get; init; } = new();
}

public enum ArchiveDiffStatus { Added, Removed, Modified }

public sealed class ArchiveDiffItem
{
    public ArchiveDiffStatus Status { get; init; }
    public string Path { get; init; } = "";
    public long SizeA { get; init; }
    public long SizeB { get; init; }
    public string CrcA { get; init; } = "";
    public string CrcB { get; init; } = "";
}

public sealed class ArchiveCompressOptions
{
    public string Format { get; set; } = "7z";
    public int Level { get; set; } = 5;
    public string? Password { get; set; }
    public bool EncryptFileNames { get; set; }
    public bool SolidMode { get; set; }
    public bool CreateSfx { get; set; }
    public string? SplitVolume { get; set; }
    public bool ExcludeDev { get; set; }
    public string? ExtraExcludes { get; set; }
    public bool RunInBackground { get; set; }
}

public static class ArchiveService
{
    private static readonly object _extractLock = new();

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz", ".iso",
        ".cab", ".wim", ".tgz", ".tbz2", ".txz", ".lzma", ".arj",
        ".lzh", ".z", ".001", ".jar", ".apk", ".nupkg"
    };

    private static readonly string[] DevExcludePatterns =
    {
        "node_modules", ".git", "bin", "obj", ".vs", "__pycache__", ".venv", ".idea", "dist"
    };

    public static bool IsArchiveExtension(string path)
    {
        string ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && ArchiveExtensions.Contains(ext);
    }

    public static string? Get7ZipPath()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "Tools", "7z.exe"),
            Path.Combine(baseDir, "Tools", "7za.exe"),
            Path.Combine(baseDir, "Engine", "7z.exe"),
            Path.Combine(baseDir, "7z.exe"),
            Path.Combine(baseDir, "7za.exe"),
            @"C:\Program Files\7-Zip\7z.exe",
            @"C:\Program Files (x86)\7-Zip\7z.exe",
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path)) return path;
        }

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

    public static string? Get7ZipSfxPath()
    {
        string baseDir = AppContext.BaseDirectory;
        string? sevenZip = Get7ZipPath();
        var candidates = new List<string>
        {
            Path.Combine(baseDir, "Tools", "7z.sfx"),
            Path.Combine(baseDir, "Engine", "7z.sfx"),
            Path.Combine(baseDir, "7z.sfx"),
            @"C:\Program Files\7-Zip\7z.sfx",
            @"C:\Program Files (x86)\7-Zip\7z.sfx"
        };
        if (!string.IsNullOrEmpty(sevenZip))
        {
            string? szDir = Path.GetDirectoryName(sevenZip);
            if (!string.IsNullOrEmpty(szDir))
                candidates.Insert(0, Path.Combine(szDir, "7z.sfx"));
        }
        return candidates.FirstOrDefault(File.Exists);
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
                ExtractResourceIfNeeded(asm, "frm_cleanup.Tools.7z.sfx", Path.Combine(toolsDir, "7z.sfx"));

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
        return CompressAsync(inputs, outputArchive, new ArchiveCompressOptions
        {
            Format = format,
            Level = level,
            Password = password
        }, log, ct);
    }

    public static Task<(bool Success, string Message)> CompressAsync(
        IEnumerable<string> inputs,
        string outputArchive,
        ArchiveCompressOptions options,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        var inputList = inputs.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (inputList.Count == 0)
            return Task.FromResult((false, "Không có tệp hoặc thư mục hợp lệ để nén."));

        string? sevenZip = Get7ZipPath();
        if (sevenZip == null)
        {
            if (options.Format.Equals("zip", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(options.Password) && !options.CreateSfx)
                return CompressWithBuiltInZipAsync(inputList, outputArchive, options.Level, log, ct);

            return Task.FromResult((false, "Không tìm thấy 7-Zip. Hãy cài 7-Zip, chép 7za.exe vào thư mục Tools, hoặc chọn định dạng .zip (không mật khẩu) để dùng nhân nén tích hợp."));
        }

        string? outDir = Path.GetDirectoryName(outputArchive);
        if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            Directory.CreateDirectory(outDir);

        string format = options.Format;
        var args = new List<string> { "a" };

        if (options.CreateSfx)
        {
            format = "7z";
            string? sfx = Get7ZipSfxPath();
            if (sfx == null)
                return Task.FromResult((false, "Không tìm thấy module 7z.sfx để tạo tệp tự giải nén (.exe). Hãy cài 7-Zip hoặc đặt 7z.sfx vào thư mục Tools."));
            args.Add($"-sfx\"{sfx}\"");
            if (!outputArchive.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                outputArchive = Path.ChangeExtension(outputArchive, ".exe");
        }
        else
        {
            args.Add($"-t{format}");
        }

        args.Add($"-mx={options.Level}");
        args.Add("-y");

        if (format.Equals("7z", StringComparison.OrdinalIgnoreCase) && options.SolidMode)
            args.Add("-ms=on");

        if (!string.IsNullOrEmpty(options.Password))
        {
            args.Add($"-p{QuotePassword(options.Password)}");
            if (format.Equals("7z", StringComparison.OrdinalIgnoreCase) && options.EncryptFileNames)
                args.Add("-mhe=on");
        }

        if (!string.IsNullOrWhiteSpace(options.SplitVolume) && !options.CreateSfx)
            args.Add($"-v{options.SplitVolume.Trim()}");

        if (options.ExcludeDev)
        {
            foreach (var pat in DevExcludePatterns)
                args.Add($"-xr!{pat}");
        }

        if (!string.IsNullOrWhiteSpace(options.ExtraExcludes))
        {
            foreach (var pat in options.ExtraExcludes.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                args.Add($"-xr!\"{pat}\"");
        }

        args.Add($"\"{outputArchive}\"");
        foreach (var item in inputList)
            args.Add($"\"{item}\"");

        return Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct, options.RunInBackground);
    }

    public static Task<(bool Success, string Message)> ExtractAsync(
        string archivePath,
        string outputDir,
        string? password = null,
        bool overwrite = true,
        IProgress<string>? log = null,
        CancellationToken ct = default,
        bool runInBackground = false)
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
            args.Add($"-p{QuotePassword(password)}");

        return Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct, runInBackground);
    }

    public static Task<(bool Success, string Message)> ExtractSelectedAsync(
        string archivePath,
        IEnumerable<string> internalPaths,
        string outputDir,
        string? password = null,
        bool overwrite = true,
        bool runInBackground = false,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
            return Task.FromResult((false, "Tệp nén không tồn tại."));

        var targets = internalPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
        if (targets.Count == 0)
            return Task.FromResult((false, "Chưa chọn mục nào để giải nén."));

        string? sevenZip = Get7ZipPath();
        if (sevenZip == null)
            return Task.FromResult((false, "Cần 7-Zip để giải nén từng mục chọn."));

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
            args.Add($"-p{QuotePassword(password)}");

        args.Add("--");
        foreach (var t in targets)
        {
            string clean = t.TrimEnd('/', '\\');
            args.Add($"\"{clean}\"");
            args.Add($"\"{clean}\\*\"");
        }

        return Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct, runInBackground);
    }

    public static async Task<(bool Success, string Message, string FinalOutputDir)> ExtractSmartAsync(
        string archivePath,
        string baseOutputDir,
        string? password = null,
        bool overwrite = true,
        bool runInBackground = false,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
            return (false, "Tệp nén không tồn tại.", baseOutputDir);

        var inspect = await ListEntriesAsync(archivePath, password, ct);
        string targetDir = baseOutputDir;

        if (inspect.Success && inspect.Entries.Count > 0)
        {
            var topSegments = inspect.Entries
                .Select(e => e.FullPath.Replace('\\', '/').Trim('/'))
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(p =>
                {
                    int idx = p.IndexOf('/');
                    return idx >= 0 ? p[..idx] : p;
                })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            bool singleRootFolder = topSegments.Count == 1 && inspect.Entries.Any(e =>
                e.IsDirectory && string.Equals(e.FullPath.Replace('\\', '/').Trim('/'), topSegments[0], StringComparison.OrdinalIgnoreCase)
                || e.FullPath.Replace('\\', '/').Contains('/'));

            if (!singleRootFolder)
            {
                string subName = Path.GetFileNameWithoutExtension(archivePath);
                targetDir = Path.Combine(baseOutputDir, subName);
                log?.Report($"[Smart] Tạo thư mục con: {targetDir}");
            }
            else
            {
                log?.Report($"[Smart] Archive có 1 thư mục gốc ({topSegments[0]}), giải nén thẳng vào: {targetDir}");
            }
        }

        var (ok, msg) = await ExtractAsync(archivePath, targetDir, password, overwrite, log, ct, runInBackground);
        return (ok, msg, targetDir);
    }

    public static async Task<(bool Success, string Message)> RescueExtractAsync(
        string archivePath,
        string outputDir,
        string? password = null,
        bool overwrite = true,
        bool runInBackground = false,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
            return (false, "Tệp nén không tồn tại.");

        string? sevenZip = Get7ZipPath();
        if (sevenZip == null)
            return (false, "Cần 7-Zip để thực hiện cứu dữ liệu.");

        log?.Report("🚑 Bắt đầu quét cấu trúc Archive để cứu dữ liệu...");
        var inspect = await ListEntriesAsync(archivePath, password, ct);
        if (!inspect.Success)
            return (false, inspect.Message);

        var files = inspect.Entries.Where(e => !e.IsDirectory).ToList();
        if (files.Count == 0)
            return (false, "Không tìm thấy tệp nào bên trong Archive.");

        if (!Directory.Exists(outputDir))
            Directory.CreateDirectory(outputDir);

        int rescued = 0, failed = 0;
        foreach (var f in files)
        {
            if (ct.IsCancellationRequested)
                return (false, $"Đã hủy. Đã cứu {rescued}/{files.Count} tệp.");

            var args = new List<string>
            {
                "x",
                $"\"{archivePath}\"",
                $"-o\"{outputDir}\"",
                overwrite ? "-aoa" : "-aos",
                "-y"
            };
            if (!string.IsNullOrEmpty(password))
                args.Add($"-p{QuotePassword(password)}");
            args.Add("--");
            args.Add($"\"{f.FullPath}\"");

            var (ok, _) = await Run7ZipAsync(sevenZip, string.Join(" ", args), null, ct, runInBackground);
            if (ok)
            {
                rescued++;
                log?.Report($"✓ Cứu thành công: {f.FullPath}");
            }
            else
            {
                failed++;
                log?.Report($"✗ Hỏng/lỗi CRC: {f.FullPath}");
            }
        }

        string summary = $"🚑 Cứu dữ liệu hoàn tất: {rescued} thành công, {failed} lỗi / {files.Count} tệp.";
        log?.Report(summary);
        return (rescued > 0, summary);
    }

    public static async Task<ArchiveInspectResult> ListEntriesAsync(
        string archivePath,
        string? password = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(archivePath))
            return new ArchiveInspectResult { Success = false, Message = "Tệp nén không tồn tại." };

        string? sevenZip = Get7ZipPath();
        if (sevenZip == null)
        {
            if (Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                return await ListEntriesWithBuiltInZipAsync(archivePath, ct);

            return new ArchiveInspectResult { Success = false, Message = "Không tìm thấy 7-Zip." };
        }

        var args = new List<string> { "l", "-slt", $"\"{archivePath}\"", "-y" };
        if (!string.IsNullOrEmpty(password))
            args.Add($"-p{QuotePassword(password)}");
        else
            args.Add("-p\"\""); // Fail immediately if header is encrypted instead of hanging on stdin

        var lines = new List<string>();
        var errLines = new List<string>();
        var psi = new ProcessStartInfo
        {
            FileName = sevenZip,
            Arguments = string.Join(" ", args),
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) lock (lines) lines.Add(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (errLines) errLines.Add(e.Data); };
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
            return new ArchiveInspectResult { Success = false, Message = "Đã hủy." };
        }

        string errAll = string.Join("\n", errLines);
        bool wrongPwd = errAll.Contains("Wrong password", StringComparison.OrdinalIgnoreCase)
            || errAll.Contains("Can not open encrypted archive", StringComparison.OrdinalIgnoreCase)
            || errAll.Contains("Encrypted", StringComparison.OrdinalIgnoreCase) && proc.ExitCode != 0;

        if (wrongPwd)
        {
            return new ArchiveInspectResult
            {
                Success = false,
                NeedsPassword = true,
                Message = "Archive được mã hóa mật khẩu."
            };
        }

        if (proc.ExitCode != 0 && lines.Count == 0)
        {
            return new ArchiveInspectResult
            {
                Success = false,
                Message = string.IsNullOrWhiteSpace(errAll) ? $"7-Zip mã lỗi {proc.ExitCode}" : errAll
            };
        }

        var entries = ParseSltOutput(lines);
        return new ArchiveInspectResult
        {
            Success = true,
            Message = $"Đã tải {entries.Count} mục.",
            Entries = entries
        };
    }

    private static List<ArchiveEntry> ParseSltOutput(List<string> lines)
    {
        var entries = new List<ArchiveEntry>();
        bool inBody = false;
        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void FlushEntry()
        {
            if (!props.TryGetValue("Path", out string? path) || string.IsNullOrWhiteSpace(path))
            {
                props.Clear();
                return;
            }
            bool isDir = props.TryGetValue("Folder", out string? fld) && fld == "+";
            if (!isDir && props.TryGetValue("Attributes", out string? attr) && attr.StartsWith("D", StringComparison.OrdinalIgnoreCase))
                isDir = true;

            long.TryParse(props.GetValueOrDefault("Size"), out long size);
            long.TryParse(props.GetValueOrDefault("Packed Size"), out long packed);
            DateTime? modified = null;
            if (props.TryGetValue("Modified", out string? modStr) &&
                DateTime.TryParse(modStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt))
            {
                modified = dt;
            }
            bool encrypted = props.TryGetValue("Encrypted", out string? enc) && enc == "+";

            entries.Add(new ArchiveEntry
            {
                FullPath = path.Replace('\\', '/'),
                IsDirectory = isDir,
                Size = size,
                PackedSize = packed,
                Modified = modified,
                Attributes = props.GetValueOrDefault("Attributes") ?? "",
                Crc = props.GetValueOrDefault("CRC") ?? "",
                Method = props.GetValueOrDefault("Method") ?? "",
                Encrypted = encrypted
            });
            props.Clear();
        }

        foreach (var raw in lines)
        {
            if (!inBody)
            {
                if (raw.StartsWith("----------", StringComparison.Ordinal))
                    inBody = true;
                continue;
            }

            if (string.IsNullOrWhiteSpace(raw))
            {
                FlushEntry();
                continue;
            }

            int eq = raw.IndexOf(" = ", StringComparison.Ordinal);
            if (eq > 0)
            {
                string key = raw[..eq].Trim();
                string val = raw[(eq + 3)..].Trim();
                props[key] = val;
            }
        }
        FlushEntry();
        return entries;
    }

    private static Task<ArchiveInspectResult> ListEntriesWithBuiltInZipAsync(string archivePath, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            try
            {
                using var archive = ZipFile.OpenRead(archivePath);
                var list = new List<ArchiveEntry>();
                foreach (var e in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    bool isDir = string.IsNullOrEmpty(e.Name) || e.FullName.EndsWith('/');
                    list.Add(new ArchiveEntry
                    {
                        FullPath = e.FullName.Replace('\\', '/').TrimEnd('/'),
                        IsDirectory = isDir,
                        Size = e.Length,
                        PackedSize = e.CompressedLength,
                        Modified = e.LastWriteTime.LocalDateTime,
                        Crc = e.Crc32.ToString("X8")
                    });
                }
                return new ArchiveInspectResult { Success = true, Entries = list, Message = $"Đã tải {list.Count} mục." };
            }
            catch (Exception ex)
            {
                return new ArchiveInspectResult { Success = false, Message = ex.Message };
            }
        }, ct);
    }

    public static async Task<(bool Success, string Message)> UpdateFileInArchiveAsync(
        string archivePath,
        string internalPath,
        string modifiedLocalFile,
        string? password = null,
        CancellationToken ct = default)
    {
        string? sevenZip = Get7ZipPath();
        if (sevenZip == null) return (false, "Cần 7-Zip để cập nhật tệp trong Archive.");

        string stageRoot = Path.Combine(Path.GetTempPath(), "WinClean7z_Upd_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string rel = internalPath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            string destStage = Path.Combine(stageRoot, rel);
            string? dir = Path.GetDirectoryName(destStage);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.Copy(modifiedLocalFile, destStage, overwrite: true);

            var args = new List<string> { "u", $"\"{archivePath}\"", $"\"{rel}\"", "-y" };
            if (!string.IsNullOrEmpty(password))
                args.Add($"-p{QuotePassword(password)}");

            return await Run7ZipAsync(sevenZip, string.Join(" ", args), null, ct, workingDirectory: stageRoot);
        }
        finally
        {
            try { if (Directory.Exists(stageRoot)) Directory.Delete(stageRoot, true); } catch { }
        }
    }

    public static async Task<(bool Success, string Message)> AddFilesToArchiveAsync(
        string archivePath,
        IEnumerable<string> localPaths,
        string targetSubPath,
        string? password = null,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        string? sevenZip = Get7ZipPath();
        if (sevenZip == null) return (false, "Cần 7-Zip để thêm tệp vào Archive.");

        var valid = localPaths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (valid.Count == 0) return (false, "Không có tệp/thư mục hợp lệ.");

        string cleanSub = targetSubPath.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar);
        if (string.IsNullOrEmpty(cleanSub))
        {
            var args = new List<string> { "a", $"\"{archivePath}\"", "-y" };
            if (!string.IsNullOrEmpty(password)) args.Add($"-p{QuotePassword(password)}");
            foreach (var p in valid) args.Add($"\"{p}\"");
            return await Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct);
        }

        string stageRoot = Path.Combine(Path.GetTempPath(), "WinClean7z_Add_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string targetDir = Path.Combine(stageRoot, cleanSub);
            Directory.CreateDirectory(targetDir);
            foreach (var src in valid)
            {
                string name = Path.GetFileName(src.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                string dst = Path.Combine(targetDir, name);
                if (File.Exists(src))
                    File.Copy(src, dst, true);
                else if (Directory.Exists(src))
                    CopyDirectory(src, dst);
            }

            string topFolder = cleanSub.Split(Path.DirectorySeparatorChar)[0];
            var args = new List<string> { "a", $"\"{archivePath}\"", $"\"{topFolder}\"", "-y" };
            if (!string.IsNullOrEmpty(password)) args.Add($"-p{QuotePassword(password)}");
            return await Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct, workingDirectory: stageRoot);
        }
        finally
        {
            try { if (Directory.Exists(stageRoot)) Directory.Delete(stageRoot, true); } catch { }
        }
    }

    public static async Task<(bool Success, string Message)> CreateFolderInArchiveAsync(
        string archivePath,
        string internalFolderPath,
        string? password = null,
        CancellationToken ct = default)
    {
        string? sevenZip = Get7ZipPath();
        if (sevenZip == null) return (false, "Cần 7-Zip để tạo thư mục trong Archive.");

        string stageRoot = Path.Combine(Path.GetTempPath(), "WinClean7z_Mkdir_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string rel = internalFolderPath.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar);
            if (string.IsNullOrEmpty(rel)) return (false, "Tên thư mục không hợp lệ.");
            Directory.CreateDirectory(Path.Combine(stageRoot, rel));

            string topFolder = rel.Split(Path.DirectorySeparatorChar)[0];
            var args = new List<string> { "a", $"\"{archivePath}\"", $"\"{topFolder}\"", "-y" };
            if (!string.IsNullOrEmpty(password)) args.Add($"-p{QuotePassword(password)}");
            return await Run7ZipAsync(sevenZip, string.Join(" ", args), null, ct, workingDirectory: stageRoot);
        }
        finally
        {
            try { if (Directory.Exists(stageRoot)) Directory.Delete(stageRoot, true); } catch { }
        }
    }

    public static Task<(bool Success, string Message)> RenameEntryInArchiveAsync(
        string archivePath,
        string oldInternalPath,
        string newInternalPath,
        string? password = null,
        CancellationToken ct = default)
    {
        string? sevenZip = Get7ZipPath();
        if (sevenZip == null) return Task.FromResult((false, "Cần 7-Zip để đổi tên trong Archive."));

        var args = new List<string>
        {
            "rn",
            $"\"{archivePath}\"",
            $"\"{oldInternalPath.Replace('\\', '/').TrimEnd('/')}\"",
            $"\"{newInternalPath.Replace('\\', '/').TrimEnd('/')}\"",
            "-y"
        };
        if (!string.IsNullOrEmpty(password)) args.Add($"-p{QuotePassword(password)}");
        return Run7ZipAsync(sevenZip, string.Join(" ", args), null, ct);
    }

    public static Task<(bool Success, string Message)> DeleteEntriesInArchiveAsync(
        string archivePath,
        IEnumerable<string> internalPaths,
        string? password = null,
        CancellationToken ct = default)
    {
        string? sevenZip = Get7ZipPath();
        if (sevenZip == null) return Task.FromResult((false, "Cần 7-Zip để xóa mục trong Archive."));

        var paths = internalPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
        if (paths.Count == 0) return Task.FromResult((false, "Chưa chọn mục nào."));

        var args = new List<string> { "d", $"\"{archivePath}\"", "-y" };
        if (!string.IsNullOrEmpty(password)) args.Add($"-p{QuotePassword(password)}");
        args.Add("--");
        foreach (var p in paths)
            args.Add($"\"{p.Replace('\\', '/').TrimEnd('/')}\"");

        return Run7ZipAsync(sevenZip, string.Join(" ", args), null, ct);
    }

    public static async Task<(bool Success, string Message, List<ArchiveDiffItem> Diffs)> CompareArchivesAsync(
        string archiveA,
        string archiveB,
        string? pwdA = null,
        string? pwdB = null,
        CancellationToken ct = default)
    {
        var resA = await ListEntriesAsync(archiveA, pwdA, ct);
        if (!resA.Success) return (false, "Archive A: " + resA.Message, new List<ArchiveDiffItem>());
        var resB = await ListEntriesAsync(archiveB, pwdB, ct);
        if (!resB.Success) return (false, "Archive B: " + resB.Message, new List<ArchiveDiffItem>());

        var mapA = resA.Entries.Where(e => !e.IsDirectory)
            .GroupBy(e => e.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var mapB = resB.Entries.Where(e => !e.IsDirectory)
            .GroupBy(e => e.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var diffs = new List<ArchiveDiffItem>();

        foreach (var kv in mapB)
        {
            if (!mapA.TryGetValue(kv.Key, out var a))
            {
                diffs.Add(new ArchiveDiffItem
                {
                    Status = ArchiveDiffStatus.Added,
                    Path = kv.Key,
                    SizeB = kv.Value.Size,
                    CrcB = kv.Value.Crc
                });
            }
            else if (a.Size != kv.Value.Size || !string.Equals(a.Crc, kv.Value.Crc, StringComparison.OrdinalIgnoreCase))
            {
                diffs.Add(new ArchiveDiffItem
                {
                    Status = ArchiveDiffStatus.Modified,
                    Path = kv.Key,
                    SizeA = a.Size,
                    SizeB = kv.Value.Size,
                    CrcA = a.Crc,
                    CrcB = kv.Value.Crc
                });
            }
        }

        foreach (var kv in mapA)
        {
            if (!mapB.ContainsKey(kv.Key))
            {
                diffs.Add(new ArchiveDiffItem
                {
                    Status = ArchiveDiffStatus.Removed,
                    Path = kv.Key,
                    SizeA = kv.Value.Size,
                    CrcA = kv.Value.Crc
                });
            }
        }

        diffs.Sort((x, y) => string.Compare(x.Path, y.Path, StringComparison.OrdinalIgnoreCase));
        return (true, $"Khác biệt: {diffs.Count} mục.", diffs);
    }

    public static Task<(bool Success, string Message)> SplitFileBinaryAsync(
        string sourceFile,
        string outputDir,
        long partSizeBytes,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                if (!File.Exists(sourceFile)) return (false, "Tệp nguồn không tồn tại.");
                if (partSizeBytes <= 0) return (false, "Kích thước phần phải lớn hơn 0.");
                if (!Directory.Exists(outputDir)) Directory.CreateDirectory(outputDir);

                string baseName = Path.GetFileName(sourceFile);
                byte[] buffer = new byte[1024 * 1024];
                int partIndex = 1;

                using var fs = File.OpenRead(sourceFile);
                while (fs.Position < fs.Length)
                {
                    ct.ThrowIfCancellationRequested();
                    string partPath = Path.Combine(outputDir, $"{baseName}.{partIndex:D3}");
                    long remaining = partSizeBytes;
                    using (var outFs = File.Create(partPath))
                    {
                        while (remaining > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            int toRead = (int)Math.Min(buffer.Length, remaining);
                            int read = fs.Read(buffer, 0, toRead);
                            if (read <= 0) break;
                            outFs.Write(buffer, 0, read);
                            remaining -= read;
                        }
                    }
                    log?.Report($"+ {Path.GetFileName(partPath)}");
                    partIndex++;
                }

                return (true, $"Đã tách thành {partIndex - 1} phần.");
            }
            catch (OperationCanceledException)
            {
                return (false, "Đã hủy tách tệp.");
            }
            catch (Exception ex)
            {
                return (false, "Lỗi tách tệp: " + ex.Message);
            }
        }, ct);
    }

    public static Task<(bool Success, string Message)> MergeFileBinaryAsync(
        string firstPartPath,
        string outputFile,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                if (!File.Exists(firstPartPath)) return (false, "Không tìm thấy tệp .001.");
                string dir = Path.GetDirectoryName(firstPartPath) ?? "";
                string fileName = Path.GetFileName(firstPartPath);
                if (!fileName.EndsWith(".001", StringComparison.OrdinalIgnoreCase))
                    return (false, "Vui lòng chọn tệp phần đầu tiên (.001).");

                string baseName = fileName[..^4];
                string? outDir = Path.GetDirectoryName(outputFile);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                    Directory.CreateDirectory(outDir);

                byte[] buffer = new byte[1024 * 1024];
                int partIndex = 1;
                using var outFs = File.Create(outputFile);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    string partPath = Path.Combine(dir, $"{baseName}.{partIndex:D3}");
                    if (!File.Exists(partPath)) break;

                    log?.Report($"🔗 Ghép {Path.GetFileName(partPath)}...");
                    using var inFs = File.OpenRead(partPath);
                    int read;
                    while ((read = inFs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        outFs.Write(buffer, 0, read);
                    }
                    partIndex++;
                }

                return (true, $"Đã ghép {partIndex - 1} phần thành: {outputFile}");
            }
            catch (OperationCanceledException)
            {
                return (false, "Đã hủy ghép tệp.");
            }
            catch (Exception ex)
            {
                return (false, "Lỗi ghép tệp: " + ex.Message);
            }
        }, ct);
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

        var args = new List<string> { "t", $"\"{archivePath}\"", "-y" };
        if (!string.IsNullOrEmpty(password))
            args.Add($"-p{QuotePassword(password)}");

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

        var args = new List<string> { "l", $"\"{archivePath}\"", "-y" };
        if (!string.IsNullOrEmpty(password))
            args.Add($"-p{QuotePassword(password)}");

        return Run7ZipAsync(sevenZip, string.Join(" ", args), log, ct);
    }

    private static string QuotePassword(string password)
    {
        return "\"" + password.Replace("\"", "\\\"") + "\"";
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)));
    }

    private static async Task<(bool Success, string Message)> Run7ZipAsync(
        string exePath,
        string arguments,
        IProgress<string>? log,
        CancellationToken ct,
        bool belowNormalPriority = false,
        string? workingDirectory = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        if (!string.IsNullOrEmpty(workingDirectory))
            psi.WorkingDirectory = workingDirectory;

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
        if (belowNormalPriority)
        {
            try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        }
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
