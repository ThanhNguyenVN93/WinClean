using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

/// <summary>
/// Quét nhanh bằng cách gọi WizTree CLI — WizTree đọc trực tiếp NTFS MFT nên nhanh hơn rất nhiều so với liệt kê
/// thư mục đệ quy. Không đóng gói/phân phối wiztree64.exe cùng bộ cài WinClean (vướng "WizTree Distribution
/// License" nếu đóng gói kèm ứng dụng khác để phân phối) — thay vào đó, nếu máy chưa có, tự tải bản portable
/// chính chủ từ diskanalyzer.com về %LocalAppData%\WinClean\Tools khi người dùng dùng tính năng này, giống việc
/// người dùng tự tải về máy cá nhân của họ (đúng điều kiện "Free for Personal Use" của WizTree — không phân phối lại,
/// không dùng thương mại). Nếu không tải được/không chạy được, tự rơi về bộ quét .NET có sẵn (fallback).
/// </summary>
internal static class WizTreeScanner
{
    private const string PortableZipUrl = "https://diskanalyzer.com/files/wiztree_4_34_portable.zip";
    private const long MaxZipBytes = 30L * 1024 * 1024;
    private const long MaxExtractedBytes = 80L * 1024 * 1024;
    private const int MaxZipEntries = 64;
    private const int MaxRedirects = 5;

    private static readonly string InstallDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinClean", "Tools");

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    private static bool VerifyAuthenticodeSignature(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return false;
            var actionGenericVerifyV2 = new Guid("{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}");
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                pcwszFilePath = filePath,
            };
            IntPtr pFileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            IntPtr pTrustData = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_DATA>());
            try
            {
                Marshal.StructureToPtr(fileInfo, pFileInfo, false);
                var trustData = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                    dwUIChoice = 2, // WTD_UI_NONE
                    fdwRevocationChecks = 0, // WTD_REVOKE_NONE (fast, works offline)
                    dwUnionChoice = 1, // WTD_CHOICE_FILE
                    pFile = pFileInfo,
                    dwStateAction = 1, // WTD_STATEACTION_VERIFY
                };
                Marshal.StructureToPtr(trustData, pTrustData, false);
                int status = WinVerifyTrust(IntPtr.Zero, actionGenericVerifyV2, pTrustData);
                try
                {
                    var verifiedData = Marshal.PtrToStructure<WINTRUST_DATA>(pTrustData);
                    if (verifiedData.hWVTStateData != IntPtr.Zero)
                    {
                        verifiedData.dwStateAction = 2; // WTD_STATEACTION_CLOSE
                        Marshal.StructureToPtr(verifiedData, pTrustData, false);
                        WinVerifyTrust(IntPtr.Zero, actionGenericVerifyV2, pTrustData);
                    }
                }
                catch { }
                if (status != 0) return false;

                using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(filePath));
                string simpleName = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
                return simpleName.StartsWith("Antibody Software", StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                Marshal.FreeHGlobal(pFileInfo);
                Marshal.FreeHGlobal(pTrustData);
            }
        }
        catch
        {
            return false;
        }
    }

    private static bool TryFindExecutable(out string exePath)
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates = Environment.Is64BitOperatingSystem
            ? new[]
            {
                Path.Combine(baseDir, "wiztree64.exe"),
                Path.Combine(baseDir, "Tools", "wiztree64.exe"),
                Path.Combine(baseDir, "wiztree.exe"),
                Path.Combine(baseDir, "Tools", "wiztree.exe"),
                Path.Combine(InstallDir, "wiztree64.exe"),
                Path.Combine(InstallDir, "wiztree.exe"),
            }
            : new[]
            {
                Path.Combine(baseDir, "wiztree.exe"),
                Path.Combine(baseDir, "Tools", "wiztree.exe"),
                Path.Combine(InstallDir, "wiztree.exe"),
            };
        foreach (var c in candidates)
        {
            if (File.Exists(c) && VerifyAuthenticodeSignature(c)) { exePath = c; return true; }
        }
        exePath = "";
        return false;
    }

    private static bool IsTrustedDiskAnalyzerUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
        if (!uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)) return false;

        return uri.Host.Equals("diskanalyzer.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".diskanalyzer.com", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<HttpResponseMessage?> SendTrustedGetAsync(HttpClient http, string url, CancellationToken token)
    {
        string currentUrl = url;
        for (int i = 0; i <= MaxRedirects; i++)
        {
            if (!IsTrustedDiskAnalyzerUrl(currentUrl))
                return null;

            var resp = await http.GetAsync(currentUrl, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)resp.StatusCode is >= 300 and < 400 && resp.Headers.Location != null)
            {
                var nextUri = resp.Headers.Location.IsAbsoluteUri
                    ? resp.Headers.Location
                    : new Uri(new Uri(currentUrl), resp.Headers.Location);
                resp.Dispose();
                currentUrl = nextUri.ToString();
                continue;
            }
            return resp;
        }
        return null;
    }

    private static async Task<bool> TryDownloadAndInstallAsync(CancellationToken token)
    {
        string zipPath = Path.Combine(Path.GetTempPath(), $"wiztree_portable_{Guid.NewGuid():N}.zip");
        string stagingDir = Path.Combine(Path.GetTempPath(), $"wiztree_stage_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(InstallDir);
            Directory.CreateDirectory(stagingDir);

            using (var handler = new HttpClientHandler { AllowAutoRedirect = false })
            using (var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) })
            using (var response = await SendTrustedGetAsync(http, PortableZipUrl, token))
            {
                if (response == null) return false;
                response.EnsureSuccessStatusCode();

                if (response.Content.Headers.ContentLength is long len && len > MaxZipBytes)
                    return false;

                await using var netStream = await response.Content.ReadAsStreamAsync(token);
                await using var fs = File.Create(zipPath);
                var buf = new byte[81920];
                long totalDownloaded = 0;
                int read;
                while ((read = await netStream.ReadAsync(buf, token)) > 0)
                {
                    totalDownloaded += read;
                    if (totalDownloaded > MaxZipBytes) return false;
                    await fs.WriteAsync(buf.AsMemory(0, read), token);
                }
            }

            string stagingRoot = Path.GetFullPath(stagingDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                if (archive.Entries.Count > MaxZipEntries) return false;
                long totalExtracted = 0;
                var extractBuf = new byte[81920];

                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue; // directory
                    if (entry.Length < 0 || entry.Length > MaxExtractedBytes) return false;

                    string destPath = Path.GetFullPath(Path.Combine(stagingRoot, entry.FullName));
                    if (!destPath.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                        return false; // Zip-Slip

                    if (!entry.FullName.Equals("wiztree64.exe", StringComparison.OrdinalIgnoreCase) &&
                        !entry.FullName.Equals("wiztree.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        totalExtracted += entry.Length;
                        if (totalExtracted > MaxExtractedBytes) return false;
                        continue;
                    }

                    using var src = entry.Open();
                    using var dst = File.Create(destPath);
                    int read;
                    while ((read = src.Read(extractBuf, 0, extractBuf.Length)) > 0)
                    {
                        totalExtracted += read;
                        if (totalExtracted > MaxExtractedBytes) return false;
                        dst.Write(extractBuf, 0, read);
                    }
                }
            }

            string staged64 = Path.Combine(stagingDir, "wiztree64.exe");
            string staged32 = Path.Combine(stagingDir, "wiztree.exe");
            bool valid64 = File.Exists(staged64) && VerifyAuthenticodeSignature(staged64);
            bool valid32 = File.Exists(staged32) && VerifyAuthenticodeSignature(staged32);
            if (!valid64 && !valid32) return false;

            if (valid64) File.Copy(staged64, Path.Combine(InstallDir, "wiztree64.exe"), overwrite: true);
            if (valid32) File.Copy(staged32, Path.Combine(InstallDir, "wiztree.exe"), overwrite: true);
            return true;
        }
        catch
        {
            return false; // mất mạng, URL đổi, không ghi được file... đều rơi về fallback, không chặn việc quét
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { /* ignore */ }
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { /* ignore */ }
        }
    }

    public static async Task<DiskNode?> ScanAsync(string rootPath, CancellationToken token)
    {
        if (!TryFindExecutable(out var exePath))
        {
            if (!await TryDownloadAndInstallAsync(token)) return null;
            if (!TryFindExecutable(out exePath)) return null;
        }

        string csvPath = Path.Combine(Path.GetTempPath(), $"wiztree_scan_{Guid.NewGuid():N}.csv");
        try
        {
            var psi = new ProcessStartInfo(exePath,
                $"\"{rootPath}\" /export=\"{csvPath}\" /admin=1 /exportfolders=1 /exportfiles=1")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            using var process = Process.Start(psi);
            if (process is null) return null;

            await process.WaitForExitAsync(token);
            if (token.IsCancellationRequested) return null;
            if (process.ExitCode != 0 || !File.Exists(csvPath)) return null;

            return ParseCsv(csvPath, rootPath);
        }
        catch
        {
            return null; // bất kỳ lỗi gì (không có quyền, thiếu file, exe hỏng...) đều rơi về fallback, không làm hỏng cả lượt quét
        }
        finally
        {
            try { if (File.Exists(csvPath)) File.Delete(csvPath); } catch { /* ignore */ }
        }
    }

    private static DiskNode? ParseCsv(string csvPath, string rootPath)
    {
        // Dòng đầu CSV của WizTree là thông báo "generated by WizTree...", dòng tiêu đề cột nằm ở dòng kế tiếp —
        // nên dò vài dòng đầu để tìm đúng dòng tiêu đề có cột "File Name" thay vì giả định cố định vị trí dòng.
        string[] lines;
        try { lines = File.ReadAllLines(csvPath, Encoding.UTF8); }
        catch { return null; }

        int headerIdx = -1;
        string[] headers = Array.Empty<string>();
        for (int i = 0; i < lines.Length && i < 5; i++)
        {
            var fields = SplitCsvLine(lines[i]);
            if (fields.Any(f => f.Equals("File Name", StringComparison.OrdinalIgnoreCase)))
            {
                headerIdx = i;
                headers = fields;
                break;
            }
        }
        if (headerIdx < 0) return null;

        int nameIdx = Array.FindIndex(headers, h => h.Equals("File Name", StringComparison.OrdinalIgnoreCase));
        int sizeIdx = Array.FindIndex(headers, h => h.Equals("Size", StringComparison.OrdinalIgnoreCase));
        if (nameIdx < 0 || sizeIdx < 0) return null;

        var nodesByPath = new Dictionary<string, DiskNode>(StringComparer.OrdinalIgnoreCase);

        static string NormalizeKey(string path)
        {
            string trimmed = path.TrimEnd('\\');
            // ổ đĩa gốc "C:" -> chuẩn hóa thành "C:\" để khớp với rootPath truyền vào (vd từ DriveInfo.Name)
            if (trimmed.Length == 2 && trimmed[1] == ':') return trimmed + "\\";
            return trimmed;
        }

        for (int i = headerIdx + 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var fields = SplitCsvLine(lines[i]);
            if (fields.Length <= nameIdx || fields.Length <= sizeIdx) continue;

            string rawPath = fields[nameIdx];
            if (string.IsNullOrWhiteSpace(rawPath)) continue;
            if (!long.TryParse(fields[sizeIdx], out long size)) continue;
            // Cột "Attributes" của WizTree là TỔNG các cờ thuộc tính (1=ReadOnly, 2=Hidden, 4=System, 32=Archive...),
            // KHÔNG mã hóa việc đây có phải thư mục hay không — dùng sai cột này khiến mọi thư mục bị nhận nhầm
            // thành file (sai màu cam/xanh trên treemap, không click để đi vào trong được). Cách đúng: tên thư mục
            // trong cột "File Name" do WizTree xuất ra luôn kết thúc bằng dấu "\".
            bool isDir = rawPath.EndsWith('\\');

            string key = NormalizeKey(rawPath);
            string name = Path.GetFileName(key);
            if (string.IsNullOrEmpty(name)) name = key;

            nodesByPath[key] = new DiskNode { Name = name, FullPath = key, IsDirectory = isDir, SizeBytes = size };
        }

        string rootKey = NormalizeKey(rootPath);
        DiskNode? root = null;

        foreach (var (path, node) in nodesByPath)
        {
            if (path.Equals(rootKey, StringComparison.OrdinalIgnoreCase)) { root = node; continue; }

            string? parentPath = Path.GetDirectoryName(path);
            if (parentPath is null) continue;
            string parentKey = NormalizeKey(parentPath);
            if (nodesByPath.TryGetValue(parentKey, out var parent))
                parent.Children.Add(node);
        }

        if (root is null) return null;
        SortRecursive(root);
        return root;
    }

    private static void SortRecursive(DiskNode node)
    {
        node.Children.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
        foreach (var child in node.Children)
            if (child.IsDirectory) SortRecursive(child);
    }

    private static string[] SplitCsvLine(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else inQuotes = false;
                }
                else sb.Append(c);
            }
            else
            {
                if (c == '"') inQuotes = true;
                else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
        }
        fields.Add(sb.ToString());
        return fields.ToArray();
    }
}
