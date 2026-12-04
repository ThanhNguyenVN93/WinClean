using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using frm_cleanup.UI;

namespace frm_cleanup.Core;

public sealed record SoftwareUpdateInfo
{
    public string Name { get; init; } = "";
    public string Id { get; init; } = "";
    public string Version { get; init; } = "";
    public string Available { get; init; } = "";
    public string Source { get; init; } = "";
}

public sealed class UpgradeResult
{
    public bool Success { get; init; }
    public bool RebootRequired { get; init; }
    public bool AmbiguousVersions { get; init; }
}

/// <summary>Kiểm tra phần mềm có bản cập nhật mới bằng winget (chạy sẵn trên Windows 10/11 hiện đại) —
/// chạy "winget.exe upgrade" rồi parse bảng text trả về. Các kỹ thuật dò lỗi/ghép nguồn/đệ quy dưới đây
/// học theo cách Winget Manager (ThanhNguyenVN93/Winget-Manager) đã làm.</summary>
public static class SoftwareUpdateService
{
    private const int RecheckConcurrency = 6;

    private static readonly Regex AnsiEscape = new("\u001B\\[[0-9;]*m", RegexOptions.Compiled);
    private static readonly Regex FooterLine = new(@"^\s*\d+\s+(package|upgrade)s?\s+(found|available)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PreReleaseChannel = new(@"(?<![A-Za-z])(beta|dev|canary|nightly|insider|alpha|preview)(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // winget từ chối xử lý khi tên trùng với nhiều phiên bản đã cài (vd 2 bản Chrome) — pin lại bằng --version của bản đang cài để tự xử lý thay vì báo lỗi.
    private static readonly Regex MultipleVersionsError = new("Multiple versions of this package are installed", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // winget không cho sửa gói phạm vi user khi tiến trình đang chạy quyền Admin (WinClean luôn chạy Admin) — gợi ý rõ nguyên nhân thay vì chỉ báo "lỗi".
    private static readonly Regex UserScopeElevatedError = new("user scope cannot be .* when running with administrator", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static bool IsPreReleaseChannel(string name, string id) => PreReleaseChannel.IsMatch(name) || PreReleaseChannel.IsMatch(id);

    public static int RunWinget(string args, Action<string> onLine, CancellationToken token)
    {
        var psi = new ProcessStartInfo("winget.exe")
        {
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false, false),
            StandardErrorEncoding = new UTF8Encoding(false, false),
        };

        using var proc = new Process { StartInfo = psi };
        var lineLock = new object();
        var outEof = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var errEof = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) outEof.TrySetResult(true);
            else lock (lineLock) onLine(e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) errEof.TrySetResult(true);
            else lock (lineLock) onLine(e.Data);
        };
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        while (!proc.WaitForExit(250))
        {
            if (token.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                break;
            }
        }
        if (!proc.HasExited)
            proc.WaitForExit(3000);
        if (!token.IsCancellationRequested)
            Task.WhenAll(outEof.Task, errEof.Task).Wait(3000);
        return proc.HasExited ? proc.ExitCode : -1;
    }

    public static string RunWingetCapture(string args, CancellationToken token)
    {
        var sb = new StringBuilder();
        RunWinget(args, line => sb.AppendLine(line), token);
        return sb.ToString();
    }

    /// <summary>Quét bản cập nhật: gộp nguồn mặc định (winget) + nguồn msstore (thường bị bỏ sót nếu quét gộp cả hai cùng lúc),
    /// sau đó dò lại từng gói đã cài mà vòng quét gộp bỏ sót (winget đôi khi lặng lẽ bỏ qua gói khi có nhiều kết quả trùng tên).</summary>
    public static List<SoftwareUpdateInfo> ScanUpgrades(Action<string>? onLine, CancellationToken token, bool includeBeta = false)
    {
        var raw = new StringBuilder();
        RunWinget("upgrade --accept-source-agreements", line => { raw.AppendLine(line); onLine?.Invoke(line); }, token);
        var updates = ParseUpgradeOutput(raw.ToString(), includeBeta);
        var seenIds = new HashSet<string>(updates.Select(u => u.Id), StringComparer.OrdinalIgnoreCase);

        token.ThrowIfCancellationRequested();
        onLine?.Invoke("");
        onLine?.Invoke(Strings.T("--- Quét thêm nguồn Microsoft Store ---", "--- Scanning Microsoft Store source ---"));
        var rawMsStore = new StringBuilder();
        RunWinget("upgrade --source msstore --accept-source-agreements", line => { rawMsStore.AppendLine(line); onLine?.Invoke(line); }, token);
        foreach (var pkg in ParseUpgradeOutput(rawMsStore.ToString(), includeBeta))
        {
            if (!seenIds.Add(pkg.Id)) continue;
            updates.Add(pkg with { Source = string.IsNullOrWhiteSpace(pkg.Source) ? "msstore" : pkg.Source });
        }

        token.ThrowIfCancellationRequested();
        RecheckMissedUpdates(updates, seenIds, onLine, token, includeBeta);

        return updates;
    }

    /// <summary>Dò lại riêng từng gói đã cài mà không xuất hiện trong kết quả quét gộp — chạy song song có giới hạn (6 cùng lúc)
    /// để không quá chậm. winget có thể bỏ sót 1 gói trong lần quét gộp mà không báo lỗi gì.</summary>
    private static void RecheckMissedUpdates(List<SoftwareUpdateInfo> updates, HashSet<string> seenIds, Action<string>? onLine, CancellationToken token, bool includeBeta)
    {
        var rawInstalled = RunWingetCapture("list --accept-source-agreements", token);
        var installed = ParseUpgradeOutput(rawInstalled, includeBeta: true, requireAvailable: false);
        var toRecheck = installed.Where(p => !seenIds.Contains(p.Id) && !string.IsNullOrWhiteSpace(p.Id)).ToList();
        if (toRecheck.Count == 0) return;

        onLine?.Invoke("");
        onLine?.Invoke(Strings.T($"--- Dò lại {toRecheck.Count} gói chưa xuất hiện trong kết quả quét gộp ---", $"--- Rechecking {toRecheck.Count} package(s) missed by the bulk scan ---"));

        using var gate = new SemaphoreSlim(RecheckConcurrency);
        var tasks = toRecheck.Select(pkg => Task.Run(() =>
        {
            gate.Wait(token);
            try
            {
                if (token.IsCancellationRequested) return new List<SoftwareUpdateInfo>();
                string raw = RunWingetCapture($"upgrade --id \"{pkg.Id}\" --exact --accept-source-agreements", token);
                return ParseUpgradeOutput(raw, includeBeta, requireAvailable: true);
            }
            catch { return new List<SoftwareUpdateInfo>(); }
            finally { gate.Release(); }
        }, CancellationToken.None)).ToArray();

        try
        {
            Task.WaitAll(tasks, token);
        }
        finally
        {
            // Ensure all already-started tasks exit their finally { gate.Release(); } before disposing gate.
            try { Task.WaitAll(tasks); } catch { }
        }

        foreach (var found in tasks.SelectMany(t => t.Result))
        {
            if (!seenIds.Add(found.Id)) continue;
            updates.Add(found);
        }
    }

    /// <summary>Cập nhật 1 gói — tự phát hiện thất bại qua nội dung log (không chỉ dựa exit code, vì winget đôi khi trả 0
    /// dù cài lỗi), coi mã thoát 3010 là thành công cần khởi động lại, và tự thử lại với --version khi bị lỗi "nhiều phiên bản".</summary>
    public static UpgradeResult UpgradePackage(string id, string installedVersion, Action<string> onLine, CancellationToken token)
    {
        string baseArgs = $"upgrade --id \"{id}\" --silent --accept-package-agreements --accept-source-agreements";
        var result = RunUpgradeOperation(baseArgs, onLine, token);

        if (!result.Success && result.AmbiguousVersions && !string.IsNullOrWhiteSpace(installedVersion))
        {
            onLine(Strings.T($"  => Trùng nhiều phiên bản đã cài, thử lại với --version \"{installedVersion}\"...", $"  => Multiple installed versions matched, retrying with --version \"{installedVersion}\"..."));
            result = RunUpgradeOperation($"{baseArgs} --version \"{installedVersion}\"", onLine, token);
        }
        return result;
    }

    private static UpgradeResult RunUpgradeOperation(string args, Action<string> onLine, CancellationToken token)
    {
        bool textIndicatesFailure = false;
        bool ambiguousVersions = false;
        bool rebootRequired = false;
        var gate = new object();

        void OnLine(string line)
        {
            string cleaned = AnsiEscape.Replace(line, "").Trim();
            if (string.IsNullOrEmpty(cleaned)) return;

            lock (gate)
            {
                if (cleaned.IndexOf("exit code: 3010", StringComparison.OrdinalIgnoreCase) >= 0)
                    rebootRequired = true;
                else if (cleaned.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         cleaned.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         cleaned.IndexOf("different install technology", StringComparison.OrdinalIgnoreCase) >= 0)
                    textIndicatesFailure = true;

                if (MultipleVersionsError.IsMatch(cleaned)) ambiguousVersions = true;
            }

            if (UserScopeElevatedError.IsMatch(cleaned))
                onLine(Strings.T("  Gợi ý: gói này chỉ cài cho user hiện tại — winget từ chối sửa khi chạy quyền Admin. Hãy chạy lệnh winget tương ứng từ cửa sổ không phải Admin.",
                                  "  Hint: this package is installed for the current user only — winget refuses to change it while running as Administrator. Run the equivalent winget command from a non-admin window."));

            onLine(cleaned);
        }

        int exitCode = RunWinget(args, OnLine, token);

        lock (gate)
        {
            bool success = !textIndicatesFailure && (rebootRequired || exitCode == 0 || exitCode == 3010);
            if (success && (rebootRequired || exitCode == 3010))
                onLine(Strings.T("  => Đã cài, cần khởi động lại máy để hoàn tất.", "  => Installed — a restart is required to finish."));

            return new UpgradeResult { Success = success, RebootRequired = rebootRequired || exitCode == 3010, AmbiguousVersions = ambiguousVersions };
        }
    }

    /// <summary>Parse bảng text của "winget upgrade"/"winget list" — xác định vị trí cột từ dòng header (Name/Id/Version/Available/Source).</summary>
    public static List<SoftwareUpdateInfo> ParseUpgradeOutput(string rawOutput, bool includeBeta = false, bool requireAvailable = false)
    {
        var result = new List<SoftwareUpdateInfo>();
        string clean = AnsiEscape.Replace(rawOutput, "");
        string[] lines = clean.Replace("\r\n", "\n").Split('\n');

        int headerIdx = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains("Id") && lines[i].Contains("Version"))
            {
                headerIdx = i;
                break;
            }
        }
        if (headerIdx < 0 || headerIdx + 1 >= lines.Length) return result;

        string header = lines[headerIdx];
        int posName = 0;
        int posId = header.IndexOf("Id", StringComparison.Ordinal);
        int posVersion = header.IndexOf("Version", StringComparison.Ordinal);
        int posAvailable = header.IndexOf("Available", StringComparison.Ordinal);
        int posSource = header.IndexOf("Source", StringComparison.Ordinal);
        if (posId < 0 || posVersion < 0) return result;
        bool hasAvailable = posAvailable >= 0;
        int posEndVersion = hasAvailable ? posAvailable : (posSource >= 0 ? posSource : -1);

        for (int i = headerIdx + 2; i < lines.Length; i++)
        {
            string line = lines[i];
            if (FooterLine.IsMatch(line)) break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.TrimStart().StartsWith("---") || line.TrimStart().All(c => c == '-')) continue;

            int minLen = hasAvailable ? posAvailable : posVersion;
            if (line.Length <= minLen) continue;

            string name = Slice(line, posName, posId);
            string id = Slice(line, posId, posVersion);
            string version = posEndVersion > 0 ? Slice(line, posVersion, posEndVersion) : Slice(line, posVersion, line.Length);
            string available = hasAvailable ? (posSource > 0 ? Slice(line, posAvailable, posSource) : Slice(line, posAvailable, line.Length)) : "";
            string source = (posSource > 0 && line.Length > posSource) ? Slice(line, posSource, line.Length) : "";

            if (string.IsNullOrWhiteSpace(id)) continue;
            if ((hasAvailable || requireAvailable) && string.IsNullOrWhiteSpace(available)) continue;
            if (!includeBeta && IsPreReleaseChannel(name.Trim(), id.Trim())) continue;

            result.Add(new SoftwareUpdateInfo
            {
                Name = name.Trim(),
                Id = id.Trim(),
                Version = version.Trim(),
                Available = available.Trim(),
                Source = source.Trim(),
            });
        }
        return result;
    }

    private static string Slice(string s, int start, int end)
    {
        if (start >= s.Length) return "";
        end = Math.Min(end, s.Length);
        if (end <= start) return "";
        return s.Substring(start, end - start);
    }
}
