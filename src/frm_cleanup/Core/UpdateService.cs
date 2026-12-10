using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed record ReleaseInfo(
    Version Version,
    string TagName,
    string ZipUrl,
    string Sha256Url,
    string ReleaseNotes = "",
    DateTime? PublishedAt = null,
    long ZipSizeBytes = 0,
    string HtmlUrl = "");

public static class UpdateService
{
    public const string RepoOwner = "ThanhNguyenVN93";
    public const string RepoName = "WinClean";
    public const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    public const string AllowedAssetPrefix = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/";

    private const string TargetExeName = "WinClean.exe";
    private const long MaxSumsBytes = 1L * 1024 * 1024;
    private const long MaxZipBytes = 150L * 1024 * 1024;
    private const long MaxExtractedExeBytes = 250L * 1024 * 1024;
    private const int MaxZipEntries = 16;
    private const int MaxRedirects = 5;

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? new Version(1, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        string cleaned = tag.Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        return Version.TryParse(cleaned, out var v) ? v : null;
    }

    public static bool IsNewer(Version candidate, Version current) =>
        Normalize(candidate) > Normalize(current);

    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    public static ReleaseInfo? ParseRelease(string json, string? allowedAssetPrefix = null)
    {
        string prefix = allowedAssetPrefix ?? AllowedAssetPrefix;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True)
            return null;
        if (root.TryGetProperty("prerelease", out var preProp) && preProp.ValueKind == JsonValueKind.True)
            return null;

        string tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? "" : "";
        var version = ParseVersion(tag);
        if (version == null) return null;

        if (!root.TryGetProperty("assets", out var assetsProp) || assetsProp.ValueKind != JsonValueKind.Array)
            return null;

        string ridArch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X86
            ? "win-x86"
            : "win-x64";
        string expectedZipName = $"WinClean-v{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}-{ridArch}.zip";
        string? zipUrl = null;
        string? shaUrl = null;
        long zipSize = 0;

        foreach (var asset in assetsProp.EnumerateArray())
        {
            string name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            string url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var assetUri) ||
                !assetUri.AbsoluteUri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            if (name.Equals(expectedZipName, StringComparison.OrdinalIgnoreCase))
            {
                zipUrl = assetUri.AbsoluteUri;
                if (asset.TryGetProperty("size", out var sz) && sz.TryGetInt64(out long s))
                    zipSize = s;
            }
            else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                shaUrl = assetUri.AbsoluteUri;
            }
        }

        if (zipUrl == null || shaUrl == null) return null;

        string body = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? "" : "";
        string htmlUrl = root.TryGetProperty("html_url", out var htmlProp) ? htmlProp.GetString() ?? "" : "";
        DateTime? publishedAt = null;
        if (root.TryGetProperty("published_at", out var pubProp) &&
            DateTime.TryParse(pubProp.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
        {
            publishedAt = dt.ToLocalTime();
        }

        return new ReleaseInfo(version, tag, zipUrl, shaUrl, body, publishedAt, zipSize, htmlUrl);
    }

    public static string? ParseSha256(string sumsContent, string fileName)
    {
        if (string.IsNullOrWhiteSpace(sumsContent)) return null;
        foreach (var rawLine in sumsContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Regex.Match(rawLine.Trim(), @"^([A-Fa-f0-9]{64})\s+\*?(.+)$");
            if (!match.Success) continue;
            string hash = match.Groups[1].Value;
            string name = Path.GetFileName(match.Groups[2].Value.Trim());
            if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return hash;
        }
        return null;
    }

    public static bool VerifySha256(string filePath, string expectedHex)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(filePath);
        byte[] actual = sha.ComputeHash(fs);
        string actualHex = BitConverter.ToString(actual).Replace("-", "");
        return actualHex.Equals(expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static string ExtractExe(string zipPath, string stagingDir)
    {
        Directory.CreateDirectory(stagingDir);
        string stagingRoot = Path.GetFullPath(stagingDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > MaxZipEntries)
            throw new InvalidDataException("Update archive has too many entries.");

        long totalUncompressed = 0;
        string? extractedExe = null;

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            if (entry.Length < 0 || entry.Length > MaxExtractedExeBytes)
                throw new InvalidDataException("Update archive entry has invalid size.");

            string destPath = Path.GetFullPath(Path.Combine(stagingRoot, entry.FullName));
            if (!destPath.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Zip-Slip path traversal detected in update archive.");

            if (entry.Name.Equals(TargetExeName, StringComparison.OrdinalIgnoreCase))
            {
                string safeExePath = Path.Combine(stagingRoot, TargetExeName);
                WriteEntryBounded(entry, safeExePath, ref totalUncompressed);
                extractedExe = safeExePath;
            }
            else
            {
                totalUncompressed += entry.Length;
                if (totalUncompressed > MaxExtractedExeBytes)
                    throw new InvalidDataException("Update archive exceeds maximum allowed size.");
            }
        }

        return extractedExe ?? throw new FileNotFoundException($"'{TargetExeName}' not found in update archive.");
    }

    private static void WriteEntryBounded(ZipArchiveEntry entry, string destPath, ref long totalUncompressed)
    {
        using var src = entry.Open();
        using var dst = File.Create(destPath);
        var buf = new byte[81920];
        int read;
        while ((read = src.Read(buf, 0, buf.Length)) > 0)
        {
            totalUncompressed += read;
            if (totalUncompressed > MaxExtractedExeBytes)
                throw new InvalidDataException("Update archive exceeds maximum allowed size.");
            dst.Write(buf, 0, read);
        }
    }

    public static async Task<ReleaseInfo?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"WinClean/{CurrentVersion}");

        using var resp = await SendTrustedGetAsync(http, LatestReleaseApiUrl, allowGitHubApi: true, ct);
        if (!resp.IsSuccessStatusCode) return null;

        string json = await resp.Content.ReadAsStringAsync(ct);
        var release = ParseRelease(json);
        if (release == null || !IsNewer(release.Version, CurrentVersion)) return null;

        // If release body has no bullet list (e.g. only "**Full Changelog**: ..."), fetch commit messages between CurrentVersion and TagName.
        if (!release.ReleaseNotes.Contains("\n-") && !release.ReleaseNotes.Contains("\n*") && !release.ReleaseNotes.TrimStart().StartsWith("-"))
        {
            string? compareNotes = await TryFetchCompareNotesAsync(http, release.TagName, ct);
            if (!string.IsNullOrWhiteSpace(compareNotes))
                release = release with { ReleaseNotes = compareNotes };
        }

        return release;
    }

    private static async Task<string?> TryFetchCompareNotesAsync(HttpClient http, string targetTag, CancellationToken ct)
    {
        try
        {
            string baseTag = $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";
            string compareUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/compare/{baseTag}...{Uri.EscapeDataString(targetTag)}";
            using var resp = await SendTrustedGetAsync(http, compareUrl, allowGitHubApi: true, ct);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("commits", out var commitsProp) || commitsProp.ValueKind != JsonValueKind.Array)
                return null;

            var lines = new System.Collections.Generic.List<string>();
            foreach (var c in commitsProp.EnumerateArray())
            {
                if (c.TryGetProperty("commit", out var commitObj) &&
                    commitObj.TryGetProperty("message", out var msgProp))
                {
                    string firstLine = (msgProp.GetString() ?? "").Split('\n')[0].Trim();
                    if (!string.IsNullOrWhiteSpace(firstLine))
                        lines.Add($"- {firstLine}");
                }
            }

            if (lines.Count == 0) return null;
            lines.Reverse(); // newest first
            return string.Join(Environment.NewLine, lines);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string> DownloadAndStageUpdateAsync(ReleaseInfo release, CancellationToken ct = default)
    {
        string stagingDir = Path.Combine(Path.GetTempPath(), $"WinClean_Update_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);
        string zipPath = Path.Combine(stagingDir, "update.zip");

        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(2) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"WinClean/{CurrentVersion}");

            string sumsText;
            using (var shaResp = await SendTrustedGetAsync(http, release.Sha256Url, allowGitHubApi: false, ct))
            {
                shaResp.EnsureSuccessStatusCode();
                if (shaResp.Content.Headers.ContentLength is long sumsLen && sumsLen > MaxSumsBytes)
                    throw new InvalidDataException("SHA256SUMS.txt exceeds maximum allowed size.");

                await using var sumsStream = await shaResp.Content.ReadAsStreamAsync(ct);
                using var ms = new MemoryStream();
                var sumsBuf = new byte[8192];
                long sumsTotal = 0;
                int sumsRead;
                while ((sumsRead = await sumsStream.ReadAsync(sumsBuf, ct)) > 0)
                {
                    sumsTotal += sumsRead;
                    if (sumsTotal > MaxSumsBytes)
                        throw new InvalidDataException("SHA256SUMS.txt exceeds maximum allowed size.");
                    ms.Write(sumsBuf, 0, sumsRead);
                }
                sumsText = System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }

            string zipFileName = Path.GetFileName(new Uri(release.ZipUrl).AbsolutePath);
            string? expectedSha = ParseSha256(sumsText, zipFileName);
            if (string.IsNullOrEmpty(expectedSha))
                throw new InvalidDataException("SHA256SUMS.txt does not contain checksum for the update package.");

            using (var zipResp = await SendTrustedGetAsync(http, release.ZipUrl, allowGitHubApi: false, ct))
            {
                zipResp.EnsureSuccessStatusCode();
                if (zipResp.Content.Headers.ContentLength is long len && len > MaxZipBytes)
                    throw new InvalidDataException("Update package exceeds maximum allowed size.");

                await using var netStream = await zipResp.Content.ReadAsStreamAsync(ct);
                await using var fs = File.Create(zipPath);
                var buf = new byte[81920];
                long total = 0;
                int read;
                while ((read = await netStream.ReadAsync(buf, ct)) > 0)
                {
                    total += read;
                    if (total > MaxZipBytes) throw new InvalidDataException("Update package exceeds maximum allowed size.");
                    await fs.WriteAsync(buf.AsMemory(0, read), ct);
                }
            }

            if (!VerifySha256(zipPath, expectedSha))
                throw new InvalidDataException("SHA-256 verification failed for the downloaded update.");

            string stagedExe = ExtractExe(zipPath, Path.Combine(stagingDir, "extracted"));
            try { File.Delete(zipPath); } catch { }
            return stagedExe;
        }
        catch
        {
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { }
            throw;
        }
    }

    public static void ApplyStagedUpdateAndRestart(string stagedExePath)
    {
        if (string.IsNullOrWhiteSpace(stagedExePath) || !File.Exists(stagedExePath))
            throw new FileNotFoundException("Staged update executable was not found.", stagedExePath);

        string currentExe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? throw new InvalidOperationException("Cannot determine current executable path.");
        string backupOld = currentExe + ".old";

        try { if (File.Exists(backupOld)) File.Delete(backupOld); } catch { }
        if (File.Exists(backupOld))
            backupOld = $"{currentExe}.{Environment.ProcessId}.old";

        File.Move(currentExe, backupOld);
        try
        {
            File.Copy(stagedExePath, currentExe, overwrite: true);
        }
        catch
        {
            try { if (!File.Exists(currentExe) && File.Exists(backupOld)) File.Move(backupOld, currentExe); } catch { }
            throw;
        }

        Program.ReleaseSingleInstanceMutex();

        using var proc = Process.Start(new ProcessStartInfo(currentExe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(currentExe) ?? AppContext.BaseDirectory,
        });
    }

    private static async Task<HttpResponseMessage> SendTrustedGetAsync(HttpClient http, string url, bool allowGitHubApi, CancellationToken ct)
    {
        string currentUrl = url;
        for (int i = 0; i <= MaxRedirects; i++)
        {
            if (!IsTrustedHttpsUrl(currentUrl, allowGitHubApi && i == 0))
                throw new InvalidOperationException($"Blocked untrusted or non-HTTPS URL: {currentUrl}");

            var resp = await http.GetAsync(currentUrl, HttpCompletionOption.ResponseHeadersRead, ct);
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
        throw new InvalidOperationException("Too many redirects while contacting GitHub.");
    }

    private static bool IsTrustedHttpsUrl(string url, bool allowApiHost)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
        if (!uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)) return false;

        string host = uri.Host;
        if (allowApiHost && host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
            return true;

        return host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }
}
