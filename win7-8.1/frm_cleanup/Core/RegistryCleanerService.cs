using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public enum RegistrySection
{
    UnusedSoftware,
    MuiCache,
    FileExtensions,
    FileAssociations,
    AppPaths,
    SharedDlls
}

public sealed class RegistryIssue
{
    public RegistrySection Section { get; init; }
    public string SectionName { get; init; } = "";
    public string Hive { get; init; } = "";
    public RegistryView View { get; init; } = RegistryView.Default;
    public string SubKeyPath { get; init; } = "";
    public string? ValueName { get; init; }
    public string ValueData { get; init; } = "";
    public string Reason { get; init; } = "";
    public bool IsSelected { get; set; } = true;

    public string KeyPath => $"{Hive}\\{SubKeyPath}";

    public string FullPath => ValueName is null
        ? KeyPath
        : $"{KeyPath} -> [{ValueName}]";
}

public sealed class RegistryCleanResult
{
    public int FixedCount { get; init; }
    public int FailedCount { get; init; }
    public string? BackupFilePath { get; init; }
    public IReadOnlyList<RegistryIssue> FixedIssues { get; init; } = Array.Empty<RegistryIssue>();
}

public static class RegistryCleanerService
{
    private static readonly char[] ExtraInvalidPathChars = { '*', '?', '<', '>', '|', '"' };

    private static readonly string[] BuiltInWhitelistPrefixes =
    {
        @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\",
        @"HKLM\SYSTEM\CurrentControlSet\Control\",
        @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        @"HKCR\.eml",
        @"HKCR\.gitattributes",
        @"HKCR\.gitignore",
        @"HKCR\Applications\OpenWith.exe",
        @"HKCR\Applications\taskmgr.exe",
        @"HKLM\Software\Classes\Applications\OpenWith.exe",
        @"HKLM\Software\Classes\Applications\taskmgr.exe",
        @"HKCR\*",
        @"HKCR\AllFilesystemObjects",
        @"HKCR\Directory",
        @"HKCR\Drive",
        @"HKCR\Folder",
        @"HKCR\Unknown",
        @"HKCR\exefile",
        @"HKCR\batfile",
        @"HKCR\cmdfile",
        @"HKCR\comfile",
        @"HKCR\lnkfile",
        @"HKCR\regfile",
        @"HKCR\txtfile",
        @"HKCR\Msi.Package"
    };

    private static readonly HashSet<string> ProtectedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".bat", ".cmd", ".com", ".msi", ".lnk", ".reg", ".txt", ".ini"
    };

    private static readonly object BackupLock = new();

    public static string BackupDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "frm_cleanup", "Backups");

    public static string? LastBackupPath { get; private set; }

    public static IReadOnlyList<(RegistrySection Section, string DisplayName)> AllSections { get; } = new[]
    {
        (RegistrySection.MuiCache, "MUI Cache (App names cache)"),
        (RegistrySection.AppPaths, "Software Locations (App Paths)"),
        (RegistrySection.SharedDlls, "Shared Programs (SharedDLLs)"),
        (RegistrySection.UnusedSoftware, "Unused Software (Uninstall)"),
        (RegistrySection.FileExtensions, "File Extensions (Missing ProgID)"),
        (RegistrySection.FileAssociations, "File Associations (Missing App)"),
    };

    public static Task<List<RegistryIssue>> ScanAsync(
        IEnumerable<RegistrySection> sections,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var sectionSet = sections.ToHashSet();

        return Task.Run(() =>
        {
            var issues = new List<RegistryIssue>();
            var userIgnores = AppDataService.LoadIgnoreList()
                .Select(e => e.Key.Trim())
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .ToList();

            if (sectionSet.Contains(RegistrySection.MuiCache))
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report("Scanning MUI Cache...");
                ScanMuiCache(issues, ct);
            }

            if (sectionSet.Contains(RegistrySection.AppPaths))
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report("Scanning App Paths...");
                foreach (var view in GetViewsForHive(RegistryHive.LocalMachine))
                    ScanAppPaths(RegistryHive.LocalMachine, "HKLM", view, issues, ct);
                ScanAppPaths(RegistryHive.CurrentUser, "HKCU", RegistryView.Default, issues, ct);
            }

            if (sectionSet.Contains(RegistrySection.SharedDlls))
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report("Scanning Shared DLLs...");
                foreach (var view in GetViewsForHive(RegistryHive.LocalMachine))
                    ScanSharedDlls(view, issues, ct);
            }

            if (sectionSet.Contains(RegistrySection.UnusedSoftware))
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report("Scanning Unused Software...");
                foreach (var view in GetViewsForHive(RegistryHive.LocalMachine))
                    ScanUninstallKeys(RegistryHive.LocalMachine, "HKLM", view, issues, ct);
                ScanUninstallKeys(RegistryHive.CurrentUser, "HKCU", RegistryView.Default, issues, ct);
            }

            if (sectionSet.Contains(RegistrySection.FileExtensions))
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report("Scanning File Extensions...");
                ScanFileExtensions(issues, ct);
            }

            if (sectionSet.Contains(RegistrySection.FileAssociations))
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report("Scanning File Associations...");
                ScanFileAssociations(issues, ct);
            }

            return issues
                .Where(i => !IsWhitelisted(i) && !IsUserIgnored(i, userIgnores))
                .ToList();
        }, ct);
    }

    private static bool IsWhitelisted(RegistryIssue issue)
    {
        foreach (var prefix in BuiltInWhitelistPrefixes)
        {
            if (MatchesRegistryPrefix(issue.FullPath, issue.KeyPath, prefix))
                return true;
        }
        return false;
    }

    private static bool IsUserIgnored(RegistryIssue issue, List<string> userIgnores)
    {
        foreach (var ignore in userIgnores)
        {
            if (MatchesRegistryPrefix(issue.FullPath, issue.KeyPath, ignore))
                return true;
        }
        return false;
    }

    private static bool MatchesRegistryPrefix(string fullPath, string keyPath, string prefix)
    {
        if (prefix.EndsWith("\\"))
        {
            return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || keyPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        return fullPath.Equals(prefix, StringComparison.OrdinalIgnoreCase)
            || keyPath.Equals(prefix, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(prefix + " ->", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAccessibleRegistryException(Exception ex) =>
        ex is SecurityException or UnauthorizedAccessException or IOException;

    private static void ScanMuiCache(List<RegistryIssue> issues, CancellationToken ct)
    {
        string[] paths =
        {
            @"SOFTWARE\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache",
            @"SOFTWARE\Microsoft\Windows\ShellNoRoam\MUICache"
        };

        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        foreach (var subPath in paths)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var key = baseKey.OpenSubKey(subPath, false);
                if (key == null) continue;

                foreach (var valueName in key.GetValueNames())
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(valueName) || valueName.StartsWith("@")) continue;

                    string candidate = valueName;
                    int suffixIdx = candidate.IndexOf(".FriendlyAppName", StringComparison.OrdinalIgnoreCase);
                    if (suffixIdx > 0) candidate = candidate[..suffixIdx];
                    else
                    {
                        suffixIdx = candidate.IndexOf(".ApplicationCompany", StringComparison.OrdinalIgnoreCase);
                        if (suffixIdx > 0) candidate = candidate[..suffixIdx];
                    }

                    if (candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && IsMissingLocalFile(candidate))
                    {
                        issues.Add(new RegistryIssue
                        {
                            Section = RegistrySection.MuiCache,
                            SectionName = "MUI Cache",
                            Hive = "HKCU",
                            SubKeyPath = subPath,
                            ValueName = valueName,
                            ValueData = key.GetValue(valueName)?.ToString() ?? "",
                            Reason = $"Executable not found: {candidate}"
                        });
                    }
                }
            }
            catch (Exception ex) when (IsAccessibleRegistryException(ex))
            {
            }
        }
    }

    private static IEnumerable<RegistryView> GetViewsForHive(RegistryHive hive)
    {
        if (hive == RegistryHive.LocalMachine && Environment.Is64BitOperatingSystem)
        {
            yield return RegistryView.Registry64;
            yield return RegistryView.Registry32;
        }
        else
        {
            yield return RegistryView.Default;
        }
    }

    private static void ScanAppPaths(RegistryHive hive, string hiveName, RegistryView view, List<RegistryIssue> issues, CancellationToken ct)
    {
        const string basePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";
        string viewTag = view == RegistryView.Registry32 ? " (32-bit)" : "";
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(basePath, false);
            if (root == null) return;

            foreach (var subName in root.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var sub = root.OpenSubKey(subName, false);
                    if (sub == null) continue;

                    var rawVal = sub.GetValue(null)?.ToString();
                    if (string.IsNullOrWhiteSpace(rawVal)) continue;

                    var exePath = ExtractExecutablePath(rawVal!);
                    if (IsMissingLocalFile(exePath))
                    {
                        issues.Add(new RegistryIssue
                        {
                            Section = RegistrySection.AppPaths,
                            SectionName = "Software Locations" + viewTag,
                            Hive = hiveName,
                            View = view,
                            SubKeyPath = $"{basePath}\\{subName}",
                            ValueName = null,
                            ValueData = rawVal!,
                            Reason = $"App executable not found: {exePath}"
                        });
                    }
                }
                catch (Exception ex) when (IsAccessibleRegistryException(ex))
                {
                }
            }
        }
        catch (Exception ex) when (IsAccessibleRegistryException(ex))
        {
        }
    }

    private static void ScanSharedDlls(RegistryView view, List<RegistryIssue> issues, CancellationToken ct)
    {
        const string basePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\SharedDLLs";
        string viewTag = view == RegistryView.Registry32 ? " (32-bit)" : "";
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = baseKey.OpenSubKey(basePath, false);
            if (key == null) return;

            foreach (var valueName in key.GetValueNames())
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(valueName)) continue;

                if (IsMissingLocalFile(valueName))
                {
                    issues.Add(new RegistryIssue
                    {
                        Section = RegistrySection.SharedDlls,
                        SectionName = "Shared Programs" + viewTag,
                        Hive = "HKLM",
                        View = view,
                        SubKeyPath = basePath,
                        ValueName = valueName,
                        ValueData = key.GetValue(valueName)?.ToString() ?? "",
                        Reason = $"Shared DLL/file missing: {valueName}"
                    });
                }
            }
        }
        catch (Exception ex) when (IsAccessibleRegistryException(ex))
        {
        }
    }

    private static void ScanUninstallKeys(RegistryHive hive, string hiveName, RegistryView view, List<RegistryIssue> issues, CancellationToken ct)
    {
        const string basePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        string viewTag = view == RegistryView.Registry32 ? " (32-bit)" : "";
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(basePath, false);
            if (root == null) return;

            foreach (var subName in root.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var sub = root.OpenSubKey(subName, false);
                    if (sub == null) continue;

                    if (sub.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    if (!string.IsNullOrWhiteSpace(sub.GetValue("ParentKeyName")?.ToString())) continue;

                    var displayName = sub.GetValue("DisplayName")?.ToString();
                    var installLoc = sub.GetValue("InstallLocation")?.ToString();
                    var uninstallStr = sub.GetValue("UninstallString")?.ToString();
                    var quietUninstallStr = sub.GetValue("QuietUninstallString")?.ToString();

                    if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(installLoc)) continue;

                    var expandedLoc = Environment.ExpandEnvironmentVariables(installLoc!.Trim().Trim('"'));
                    if (IsMissingLocalDirectory(expandedLoc))
                    {
                        var exePath = ExtractExecutablePath(uninstallStr ?? "");
                        var quietExePath = ExtractExecutablePath(quietUninstallStr ?? "");

                        bool uninstallMissing = string.IsNullOrEmpty(exePath) || IsMissingLocalFile(exePath);
                        bool quietMissing = string.IsNullOrEmpty(quietExePath) || IsMissingLocalFile(quietExePath);

                        if (uninstallMissing && quietMissing)
                        {
                            issues.Add(new RegistryIssue
                            {
                                Section = RegistrySection.UnusedSoftware,
                                SectionName = "Unused Software" + viewTag,
                                Hive = hiveName,
                                View = view,
                                SubKeyPath = $"{basePath}\\{subName}",
                                ValueName = null,
                                ValueData = displayName!,
                                Reason = $"Install folder missing: {expandedLoc}"
                            });
                        }
                    }
                }
                catch (Exception ex) when (IsAccessibleRegistryException(ex))
                {
                }
            }
        }
        catch (Exception ex) when (IsAccessibleRegistryException(ex))
        {
        }
    }

    private static void ScanFileExtensions(List<RegistryIssue> issues, CancellationToken ct)
    {
        try
        {
            using var cr = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Default);
            foreach (var subName in cr.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                if (!subName.StartsWith(".") || ProtectedExtensions.Contains(subName)) continue;

                try
                {
                    using var extKey = cr.OpenSubKey(subName, false);
                    if (extKey == null || extKey.SubKeyCount > 0) continue;

                    var progId = extKey.GetValue(null)?.ToString();
                    if (string.IsNullOrWhiteSpace(progId)) continue;

                    using var progKey = cr.OpenSubKey(progId, false);
                    if (progKey == null)
                    {
                        issues.Add(new RegistryIssue
                        {
                            Section = RegistrySection.FileExtensions,
                            SectionName = "File Extensions",
                            Hive = "HKCR",
                            SubKeyPath = subName,
                            ValueName = null,
                            ValueData = progId!,
                            Reason = $"ProgID '{progId}' does not exist"
                        });
                    }
                }
                catch (Exception ex) when (IsAccessibleRegistryException(ex))
                {
                }
            }
        }
        catch (Exception ex) when (IsAccessibleRegistryException(ex))
        {
        }
    }

    private static void ScanFileAssociations(List<RegistryIssue> issues, CancellationToken ct)
    {
        try
        {
            using var cr = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Default);
            foreach (var subName in cr.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                if (subName.StartsWith(".")) continue;

                try
                {
                    using var cmdKey = cr.OpenSubKey($"{subName}\\shell\\open\\command", false);
                    if (cmdKey == null) continue;
                    if (cmdKey.GetValue("DelegateExecute") != null) continue;

                    var cmd = cmdKey.GetValue(null)?.ToString();
                    if (string.IsNullOrWhiteSpace(cmd)) continue;

                    var exePath = ExtractExecutablePath(cmd!);
                    if (IsMissingLocalFile(exePath))
                    {
                        issues.Add(new RegistryIssue
                        {
                            Section = RegistrySection.FileAssociations,
                            SectionName = "File Associations",
                            Hive = "HKCR",
                            SubKeyPath = $"{subName}\\shell\\open\\command",
                            ValueName = null,
                            ValueData = cmd!,
                            Reason = $"Associated app not found: {exePath}"
                        });
                    }
                }
                catch (Exception ex) when (IsAccessibleRegistryException(ex))
                {
                }
            }
        }
        catch (Exception ex) when (IsAccessibleRegistryException(ex))
        {
        }
    }

    private static bool IsSafeQualifiedPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        if (path.IndexOfAny(ExtraInvalidPathChars) >= 0) return false;
        return System.IO.Path.IsPathRooted(path);
    }

    private static bool IsMissingLocalFile(string path)
    {
        if (!IsSafeQualifiedPath(path)) return false;
        if (File.Exists(path)) return false;
        if (!Path.HasExtension(path) && File.Exists(path + ".exe")) return false;
        return true;
    }

    private static bool IsMissingLocalDirectory(string path) =>
        IsSafeQualifiedPath(path) && !Directory.Exists(path);

    private static string ExtractExecutablePath(string rawCommand)
    {
        if (string.IsNullOrWhiteSpace(rawCommand)) return "";
        var expanded = Environment.ExpandEnvironmentVariables(rawCommand.Trim());
        if (string.IsNullOrWhiteSpace(expanded)) return "";

        if (expanded.StartsWith("\""))
        {
            int endQuote = expanded.IndexOf('"', 1);
            if (endQuote > 1) return expanded[1..endQuote].Trim();
        }

        int searchFrom = 0;
        string? firstExeCandidate = null;
        while (searchFrom < expanded.Length)
        {
            int exeIdx = expanded.IndexOf(".exe", searchFrom, StringComparison.OrdinalIgnoreCase);
            if (exeIdx < 0) break;

            int endIdx = exeIdx + 4;
            if (endIdx == expanded.Length || char.IsWhiteSpace(expanded[endIdx]) || expanded[endIdx] is ',' or '/')
            {
                string candidate = expanded[..endIdx].Trim();
                firstExeCandidate ??= candidate;
                if (IsSafeQualifiedPath(candidate) && File.Exists(candidate))
                    return candidate;
            }

            searchFrom = endIdx;
        }

        if (firstExeCandidate is not null)
            return firstExeCandidate;

        return expanded.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
    }

    public static string? CreateBackup(IEnumerable<RegistryIssue> issues)
    {
        var list = issues.ToList();
        if (list.Count == 0) return null;

        lock (BackupLock)
        {
            Directory.CreateDirectory(BackupDirectory);
            string fullPath = GetUniqueBackupPath();

            var uniqueKeys = list
                .Where(i => !string.IsNullOrWhiteSpace(i.SubKeyPath))
                .Select(i =>
                {
                    string subPath = i.SubKeyPath;
                    var exportView = i.View;
                    if (i.View == RegistryView.Registry32 &&
                        i.Hive.Equals("HKLM", StringComparison.OrdinalIgnoreCase) &&
                        subPath.StartsWith(@"SOFTWARE\", StringComparison.OrdinalIgnoreCase))
                    {
                        subPath = @"SOFTWARE\Wow6432Node\" + subPath.Substring(@"SOFTWARE\".Length);
                        exportView = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
                    }
                    return (Key: $"{MapHiveForRegExe(i.Hive)}\\{subPath}", View: exportView);
                })
                .Distinct()
                .ToList();

            if (uniqueKeys.Count == 0) return null;

            var sb = new StringBuilder();
            sb.AppendLine("Windows Registry Editor Version 5.00");
            sb.AppendLine();
            bool exportedAny = false;

            foreach (var (regKey, view) in uniqueKeys)
            {
                string tempFile = Path.GetTempFileName();
                try
                {
                    var psi = new ProcessStartInfo("reg.exe")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    psi.AddArg("export");
                    psi.AddArg(regKey);
                    psi.AddArg(tempFile);
                    psi.AddArg("/y");
                    if (view == RegistryView.Registry32) psi.AddArg("/reg:32");
                    else if (view == RegistryView.Registry64 && Environment.Is64BitOperatingSystem) psi.AddArg("/reg:64");

                    using var proc = Process.Start(psi);
                    if (proc is null || !proc.WaitForExit(5000))
                    {
                        try { proc?.Kill(); } catch { }
                        continue;
                    }

                    if (proc.ExitCode == 0 && File.Exists(tempFile) && new FileInfo(tempFile).Length > 0)
                    {
                        var content = File.ReadAllText(tempFile);
                        var lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                            .Skip(1)
                            .ToList();
                        if (lines.Any(l => !string.IsNullOrWhiteSpace(l)))
                        {
                            sb.AppendLine(string.Join(Environment.NewLine, lines));
                            exportedAny = true;
                        }
                    }
                }
                catch
                {
                    // Ignore individual key export failures
                }
                finally
                {
                    try
                    {
                        if (File.Exists(tempFile)) File.Delete(tempFile);
                    }
                    catch { }
                }
            }

            if (!exportedAny) return null;

            File.WriteAllText(fullPath, sb.ToString(), Encoding.Unicode);
            LastBackupPath = fullPath;
            AppDataService.EnforceBackupPolicy(BackupDirectory);
            return fullPath;
        }
    }

    private static string GetUniqueBackupPath()
    {
        string baseName = $"reg_backup_{DateTime.Now:yyyy-MM-dd_HHmmss_fff}";
        string fullPath = Path.Combine(BackupDirectory, baseName + ".reg");
        int counter = 1;
        while (File.Exists(fullPath))
        {
            fullPath = Path.Combine(BackupDirectory, $"{baseName}_{counter++}.reg");
        }
        return fullPath;
    }

    public static Task<RegistryCleanResult> CleanAsync(
        IEnumerable<RegistryIssue> selectedIssues,
        CancellationToken ct = default)
    {
        var list = selectedIssues.Where(i => i.IsSelected).ToList();

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            string? backupPath = CreateBackup(list);

            int fixedCount = 0;
            int failedCount = 0;
            var fixedIssues = new List<RegistryIssue>();

            foreach (var issue in list)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var baseKey = OpenBaseKey(issue.Hive, issue.View);
                    if (issue.ValueName is null)
                    {
                        if (string.IsNullOrWhiteSpace(issue.SubKeyPath))
                        {
                            failedCount++;
                            continue;
                        }
                        baseKey.DeleteSubKeyTree(issue.SubKeyPath, throwOnMissingSubKey: false);
                        fixedCount++;
                        fixedIssues.Add(issue);
                    }
                    else
                    {
                        using var sub = baseKey.OpenSubKey(issue.SubKeyPath, writable: true);
                        if (sub != null)
                        {
                            sub.DeleteValue(issue.ValueName, throwOnMissingValue: false);
                            fixedCount++;
                            fixedIssues.Add(issue);
                        }
                        else
                        {
                            failedCount++;
                        }
                    }
                }
                catch
                {
                    failedCount++;
                }
            }

            return new RegistryCleanResult
            {
                FixedCount = fixedCount,
                FailedCount = failedCount,
                BackupFilePath = backupPath,
                FixedIssues = fixedIssues
            };
        }, ct);
    }

    public static bool UndoLastBackup() =>
        !string.IsNullOrEmpty(LastBackupPath) && ImportBackupFile(LastBackupPath!);

    public static Task<bool> UndoLastBackupAsync() =>
        string.IsNullOrEmpty(LastBackupPath)
            ? Task.FromResult(false)
            : ImportBackupFileAsync(LastBackupPath!);

    public static bool ImportBackupFile(string regFilePath)
    {
        if (string.IsNullOrWhiteSpace(regFilePath) || !File.Exists(regFilePath))
            return false;

        try
        {
            var psi = new ProcessStartInfo("reg.exe")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            psi.AddArg("import");
            psi.AddArg(regFilePath);
            if (Environment.Is64BitOperatingSystem)
                psi.AddArg("/reg:64");

            using var proc = Process.Start(psi);
            if (proc is null || !proc.WaitForExit(10000))
            {
                try { proc?.Kill(); } catch { }
                return false;
            }
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static Task<bool> ImportBackupFileAsync(string regFilePath) =>
        Task.Run(() => ImportBackupFile(regFilePath));

    private static RegistryKey OpenBaseKey(string hive, RegistryView view) => hive.ToUpperInvariant() switch
    {
        "HKCU" => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view),
        "HKLM" => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view),
        "HKCR" => RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view),
        _ => throw new ArgumentException($"Unsupported hive: {hive}")
    };

    private static string MapHiveForRegExe(string hive) => hive.ToUpperInvariant() switch
    {
        "HKCU" => "HKEY_CURRENT_USER",
        "HKLM" => "HKEY_LOCAL_MACHINE",
        "HKCR" => "HKEY_CLASSES_ROOT",
        _ => hive
    };
}
