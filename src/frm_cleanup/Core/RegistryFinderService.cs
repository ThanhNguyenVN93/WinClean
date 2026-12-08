using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace frm_cleanup.Core;

internal enum RegistryMatchKind
{
    Key,
    ValueName,
    ValueData
}

internal sealed class RegistryFinderResult
{
    public RegistryHive Hive { get; init; }
    public string HiveName { get; init; } = "";
    public string SubKeyPath { get; init; } = "";
    public string FullKeyPath => string.IsNullOrEmpty(SubKeyPath) ? HiveName : $"{HiveName}\\{SubKeyPath}";
    public string ValueName { get; init; } = "";
    public string ValueKind { get; init; } = "KEY";
    public string ValueData { get; init; } = "";
    public RegistryMatchKind MatchKind { get; init; }
}

internal sealed class RegistryFinderOptions
{
    public string Query { get; init; } = "";
    public bool MatchCase { get; init; }
    public bool WholeWord { get; init; }
    public bool SearchKeys { get; init; } = true;
    public bool SearchValueNames { get; init; } = true;
    public bool SearchValueData { get; init; } = true;
    public bool IncludeHkcr { get; init; } = true;
    public bool IncludeHkcu { get; init; } = true;
    public bool IncludeHklm { get; init; } = true;
    public bool IncludeHku { get; init; }
    public bool IncludeHkcc { get; init; }
    public int MaxResults { get; init; } = 5000;
}

internal sealed class RegistryFinderProgress
{
    public int KeysScanned { get; init; }
    public int MatchesFound { get; init; }
    public string CurrentKey { get; init; } = "";
}

internal static class RegistryFinderService
{
    public static List<RegistryFinderResult> Search(
        RegistryFinderOptions options,
        Action<RegistryFinderResult>? onMatch,
        IProgress<RegistryFinderProgress>? progress,
        CancellationToken ct)
    {
        var results = new List<RegistryFinderResult>();
        if (string.IsNullOrWhiteSpace(options.Query))
            return results;

        var hives = new List<(RegistryHive Hive, string Name)>();
        if (options.IncludeHkcr) hives.Add((RegistryHive.ClassesRoot, "HKEY_CLASSES_ROOT"));
        if (options.IncludeHkcu) hives.Add((RegistryHive.CurrentUser, "HKEY_CURRENT_USER"));
        if (options.IncludeHklm) hives.Add((RegistryHive.LocalMachine, "HKEY_LOCAL_MACHINE"));
        if (options.IncludeHku) hives.Add((RegistryHive.Users, "HKEY_USERS"));
        if (options.IncludeHkcc) hives.Add((RegistryHive.CurrentConfig, "HKEY_CURRENT_CONFIG"));

        var comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int keysScanned = 0;
        var lastReport = Environment.TickCount64;

        foreach (var (hive, hiveName) in hives)
        {
            if (ct.IsCancellationRequested || results.Count >= options.MaxResults)
                break;

            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                ScanKeyRecursive(
                    hive, hiveName, baseKey, "",
                    options, comparison, results,
                    ref keysScanned, ref lastReport,
                    onMatch, progress, ct);
            }
            catch
            {
                // Skip inaccessible hive
            }
        }

        progress?.Report(new RegistryFinderProgress
        {
            KeysScanned = keysScanned,
            MatchesFound = results.Count,
            CurrentKey = ""
        });

        return results;
    }

    private static void ScanKeyRecursive(
        RegistryHive hive,
        string hiveName,
        RegistryKey key,
        string subKeyPath,
        RegistryFinderOptions options,
        StringComparison comparison,
        List<RegistryFinderResult> results,
        ref int keysScanned,
        ref long lastReport,
        Action<RegistryFinderResult>? onMatch,
        IProgress<RegistryFinderProgress>? progress,
        CancellationToken ct)
    {
        if (ct.IsCancellationRequested || results.Count >= options.MaxResults)
            return;

        keysScanned++;
        var now = Environment.TickCount64;
        if (now - lastReport >= 120)
        {
            lastReport = now;
            progress?.Report(new RegistryFinderProgress
            {
                KeysScanned = keysScanned,
                MatchesFound = results.Count,
                CurrentKey = string.IsNullOrEmpty(subKeyPath) ? hiveName : $"{hiveName}\\{subKeyPath}"
            });
        }

        // Check key name itself
        if (options.SearchKeys && !string.IsNullOrEmpty(subKeyPath))
        {
            int lastSlash = subKeyPath.LastIndexOf('\\');
            string keyName = lastSlash >= 0 ? subKeyPath[(lastSlash + 1)..] : subKeyPath;
            if (IsMatch(keyName, options.Query, comparison, options.WholeWord))
            {
                var item = new RegistryFinderResult
                {
                    Hive = hive,
                    HiveName = hiveName,
                    SubKeyPath = subKeyPath,
                    ValueName = "",
                    ValueKind = "KEY",
                    ValueData = "",
                    MatchKind = RegistryMatchKind.Key
                };
                results.Add(item);
                onMatch?.Invoke(item);
                if (results.Count >= options.MaxResults) return;
            }
        }

        // Check values
        if (options.SearchValueNames || options.SearchValueData)
        {
            try
            {
                string[] valueNames = key.GetValueNames();
                foreach (string valName in valueNames)
                {
                    if (ct.IsCancellationRequested || results.Count >= options.MaxResults)
                        return;

                    string displayValName = string.IsNullOrEmpty(valName) ? "(Default)" : valName;
                    bool nameMatched = options.SearchValueNames &&
                                       IsMatch(displayValName, options.Query, comparison, options.WholeWord);

                    string kindStr = "";
                    string dataStr = "";
                    bool dataMatched = false;

                    if (options.SearchValueData || nameMatched)
                    {
                        try
                        {
                            var kind = key.GetValueKind(valName);
                            kindStr = FormatValueKind(kind);
                            object? raw = key.GetValue(valName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                            dataStr = FormatValueData(raw, kind);
                            if (options.SearchValueData && !nameMatched)
                            {
                                dataMatched = IsMatch(dataStr, options.Query, comparison, options.WholeWord);
                            }
                        }
                        catch
                        {
                            kindStr = "UNKNOWN";
                            dataStr = "";
                        }
                    }

                    if (nameMatched || dataMatched)
                    {
                        var item = new RegistryFinderResult
                        {
                            Hive = hive,
                            HiveName = hiveName,
                            SubKeyPath = subKeyPath,
                            ValueName = displayValName,
                            ValueKind = kindStr,
                            ValueData = dataStr.Length > 500 ? dataStr[..500] + "..." : dataStr,
                            MatchKind = nameMatched ? RegistryMatchKind.ValueName : RegistryMatchKind.ValueData
                        };
                        results.Add(item);
                        onMatch?.Invoke(item);
                        if (results.Count >= options.MaxResults) return;
                    }
                }
            }
            catch
            {
                // Skip inaccessible values
            }
        }

        // Recurse into subkeys
        string[] subKeyNames;
        try
        {
            subKeyNames = key.GetSubKeyNames();
        }
        catch
        {
            return;
        }

        foreach (string childName in subKeyNames)
        {
            if (ct.IsCancellationRequested || results.Count >= options.MaxResults)
                return;

            string childPath = string.IsNullOrEmpty(subKeyPath) ? childName : $"{subKeyPath}\\{childName}";
            try
            {
                using var childKey = key.OpenSubKey(childName, false);
                if (childKey != null)
                {
                    ScanKeyRecursive(
                        hive, hiveName, childKey, childPath,
                        options, comparison, results,
                        ref keysScanned, ref lastReport,
                        onMatch, progress, ct);
                }
            }
            catch
            {
                // Skip inaccessible subkey
            }
        }
    }

    private static bool IsMatch(string text, string query, StringComparison comparison, bool wholeWord)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        if (!wholeWord)
            return text.IndexOf(query, comparison) >= 0;

        return string.Equals(text, query, comparison);
    }

    private static string FormatValueKind(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.String => "REG_SZ",
        RegistryValueKind.ExpandString => "REG_EXPAND_SZ",
        RegistryValueKind.Binary => "REG_BINARY",
        RegistryValueKind.DWord => "REG_DWORD",
        RegistryValueKind.MultiString => "REG_MULTI_SZ",
        RegistryValueKind.QWord => "REG_QWORD",
        _ => kind.ToString()
    };

    private static string FormatValueData(object? raw, RegistryValueKind kind)
    {
        if (raw == null) return "";
        return kind switch
        {
            RegistryValueKind.Binary when raw is byte[] bytes => BitConverter.ToString(bytes).Replace("-", " "),
            RegistryValueKind.MultiString when raw is string[] arr => string.Join(" | ", arr),
            RegistryValueKind.DWord when raw is int i => $"0x{i:X8} ({unchecked((uint)i)})",
            RegistryValueKind.QWord when raw is long l => $"0x{l:X16} ({unchecked((ulong)l)})",
            _ => raw.ToString() ?? ""
        };
    }

    public static void OpenInRegEdit(string fullKeyPath)
    {
        try
        {
            using var regeditKey = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit", true);
            regeditKey?.SetValue("LastKey", fullKeyPath, RegistryValueKind.String);

            Process.Start(new ProcessStartInfo
            {
                FileName = "regedit.exe",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore if regedit cannot be launched
        }
    }

    public static (int Deleted, int Failed, string? BackupPath) DeleteResults(IReadOnlyList<RegistryFinderResult> items)
    {
        if (items.Count == 0)
            return (0, 0, null);

        string? backupPath = BackupKeys(items);
        int deleted = 0;
        int failed = 0;

        foreach (var item in items)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(item.Hive, RegistryView.Default);
                if (item.MatchKind == RegistryMatchKind.Key)
                {
                    if (!string.IsNullOrEmpty(item.SubKeyPath))
                    {
                        baseKey.DeleteSubKeyTree(item.SubKeyPath, throwOnMissingSubKey: false);
                        deleted++;
                    }
                }
                else
                {
                    using var key = baseKey.OpenSubKey(item.SubKeyPath, writable: true);
                    if (key != null)
                    {
                        string actualName = item.ValueName == "(Default)" ? "" : item.ValueName;
                        key.DeleteValue(actualName, throwOnMissingValue: false);
                        deleted++;
                    }
                    else
                    {
                        failed++;
                    }
                }
            }
            catch
            {
                failed++;
            }
        }

        return (deleted, failed, backupPath);
    }

    public static bool ExportToReg(IReadOnlyList<RegistryFinderResult> items, string outputPath)
    {
        if (items.Count == 0) return false;
        try
        {
            var exportedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            sb.AppendLine("Windows Registry Editor Version 5.00");
            sb.AppendLine();

            foreach (var item in items)
            {
                if (!exportedKeys.Add(item.FullKeyPath))
                    continue;

                string tempFile = Path.GetTempFileName();
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "reg.exe",
                        Arguments = $"export \"{item.FullKeyPath}\" \"{tempFile}\" /y",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    using var proc = Process.Start(psi);
                    proc?.WaitForExit(3000);
                    if (File.Exists(tempFile))
                    {
                        string content = File.ReadAllText(tempFile);
                        const string header = "Windows Registry Editor Version 5.00";
                        int idx = content.IndexOf(header, StringComparison.OrdinalIgnoreCase);
                        if (idx >= 0)
                            content = content[(idx + header.Length)..].TrimStart('\r', '\n');
                        sb.AppendLine(content);
                    }
                }
                catch
                {
                    // Skip failed export
                }
                finally
                {
                    try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                }
            }

            File.WriteAllText(outputPath, sb.ToString(), Encoding.Unicode);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ExportToCsv(IReadOnlyList<RegistryFinderResult> items, string outputPath)
    {
        if (items.Count == 0) return false;
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("Key Path,Value Name,Type,Data");
            foreach (var item in items)
            {
                sb.AppendLine($"{CsvEscape(item.FullKeyPath)},{CsvEscape(item.ValueName)},{CsvEscape(item.ValueKind)},{CsvEscape(item.ValueData)}");
            }
            File.WriteAllText(outputPath, sb.ToString(), Encoding.UTF8);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    private static string? BackupKeys(IReadOnlyList<RegistryFinderResult> items)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WinClean", "Backups", "RegistryFinder");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"regfinder_backup_{DateTime.Now:yyyyMMdd_HHmmss}.reg");

            var exportedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            sb.AppendLine("Windows Registry Editor Version 5.00");
            sb.AppendLine();

            foreach (var item in items)
            {
                if (!exportedKeys.Add(item.FullKeyPath))
                    continue;

                string tempFile = Path.GetTempFileName();
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "reg.exe",
                        Arguments = $"export \"{item.FullKeyPath}\" \"{tempFile}\" /y",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    using var proc = Process.Start(psi);
                    proc?.WaitForExit(3000);
                    if (File.Exists(tempFile))
                    {
                        string content = File.ReadAllText(tempFile);
                        const string header = "Windows Registry Editor Version 5.00";
                        int idx = content.IndexOf(header, StringComparison.OrdinalIgnoreCase);
                        if (idx >= 0)
                            content = content[(idx + header.Length)..].TrimStart('\r', '\n');
                        sb.AppendLine(content);
                    }
                }
                catch
                {
                    // Skip failed export
                }
                finally
                {
                    try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                }
            }

            File.WriteAllText(file, sb.ToString(), Encoding.Unicode);
            return file;
        }
        catch
        {
            return null;
        }
    }
}
