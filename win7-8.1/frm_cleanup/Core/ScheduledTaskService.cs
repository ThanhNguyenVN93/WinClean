using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public enum TaskRisk { Safe, Caution, Unknown }

public sealed class ScheduledTaskItem
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Status { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string Author { get; set; } = "";
    public bool Enabled { get; set; }
    public TaskRisk Risk { get; set; }
    public string Recommendation { get; set; } = "";
}

public static class ScheduledTaskService
{
    private static readonly string[] CautionKeywords =
    {
        "\\Microsoft\\", "WindowsDefender", "Windows\\", "\\.NET", "Chkdsk", "SystemRestore"
    };

    private static readonly string[] SafeKeywords =
    {
        "Adobe", "Google", "GoogleUpdate", "OneDrive", "Skype", "Spotify", "Dropbox",
        "NvTm", "Nvidia", "AMD", "Realtek", "CCleaner", "MicrosoftEdgeUpdate", "Opera",
        "Zoom", "Steam", "EA", "Epic", "Java", "Mozilla"
    };

    public static Task<List<ScheduledTaskItem>> GetTasksAsync() => Task.Run(() =>
    {
        var psTasks = TryGetTasksViaPowerShell();
        if (psTasks.Count > 0)
        {
            return psTasks
                .OrderBy(t => t.Risk == TaskRisk.Caution ? 0 : t.Risk == TaskRisk.Unknown ? 1 : 2)
                .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var result = new List<ScheduledTaskItem>();
        string csv = RunSchtasks("/query", "/fo", "CSV", "/v");
        if (string.IsNullOrWhiteSpace(csv)) return result;

        var lines = csv.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count < 2) return result;

        var header = ParseCsvLine(lines[0]);
        int idxFolder = header.FindIndex(h => h.Equals("TaskName", StringComparison.OrdinalIgnoreCase));
        int idxStatus = header.FindIndex(h => h.Equals("Status", StringComparison.OrdinalIgnoreCase));
        int idxAuthor = header.FindIndex(h => h.Equals("Author", StringComparison.OrdinalIgnoreCase));
        int idxTrigger = header.FindIndex(h => h.Equals("Schedule Type", StringComparison.OrdinalIgnoreCase));
        if (idxFolder < 0)
        {
            if (header.Count <= 3) return result;
            idxFolder = 1;
            idxStatus = 3;
            idxAuthor = header.Count > 7 ? 7 : -1;
            idxTrigger = header.Count > 18 ? 18 : -1;
        }

        var seen = new HashSet<string>();
        foreach (var line in lines.Skip(1))
        {
            var cols = ParseCsvLine(line);
            if (cols.Count <= idxFolder) continue;
            string fullPath = cols[idxFolder];
            if (string.IsNullOrWhiteSpace(fullPath) || fullPath == "TaskName" || !fullPath.StartsWith("\\")) continue;
            if (!seen.Add(fullPath)) continue;

            string name = fullPath.Contains('\\') ? fullPath.Substring(fullPath.LastIndexOf('\\') + 1) : fullPath;
            string status = idxStatus >= 0 && cols.Count > idxStatus ? cols[idxStatus] : "";
            string author = idxAuthor >= 0 && cols.Count > idxAuthor ? cols[idxAuthor] : "";
            string trigger = idxTrigger >= 0 && cols.Count > idxTrigger ? cols[idxTrigger] : "";
            bool enabled = !IsDisabledStatus(status);

            var item = new ScheduledTaskItem
            {
                Name = name,
                Path = fullPath,
                Status = status,
                Trigger = trigger,
                Author = author,
                Enabled = enabled,
            };
            Classify(item);
            result.Add(item);
        }

        return result
            .OrderBy(t => t.Risk == TaskRisk.Caution ? 0 : t.Risk == TaskRisk.Unknown ? 1 : 2)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    });

    private static List<ScheduledTaskItem> TryGetTasksViaPowerShell()
    {
        var list = new List<ScheduledTaskItem>();
        try
        {
            const string script = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; Get-ScheduledTask | Select-Object TaskPath,TaskName,@{N='State';E={[int]$_.State}},Author | ConvertTo-Json -Compress";
            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            using var p = Process.Start(psi);
            if (p == null) return list;
            var errTask = p.StandardError.ReadToEndAsync();
            string stdout = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(10000)) { try { p.Kill(); } catch { } return list; }
            _ = errTask.GetAwaiter().GetResult();
            if (p.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout)) return list;

            using var doc = System.Text.Json.JsonDocument.Parse(stdout);
            var root = doc.RootElement;
            if (root.ValueKind == System.Text.Json.JsonValueKind.Null) return list;
            foreach (var el in root.ValueKind == System.Text.Json.JsonValueKind.Array ? root.EnumerateArray() : Enumerable.Repeat(root, 1))
            {
                if (el.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                string taskPath = el.TryGetProperty("TaskPath", out var tp) ? tp.GetString() ?? "\\" : "\\";
                string taskName = el.TryGetProperty("TaskName", out var tn) ? tn.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(taskName)) continue;
                int state = el.TryGetProperty("State", out var st) && st.ValueKind == System.Text.Json.JsonValueKind.Number ? st.GetInt32() : 3;
                string author = el.TryGetProperty("Author", out var au) && au.ValueKind == System.Text.Json.JsonValueKind.String ? au.GetString() ?? "" : "";

                string fullPath = taskPath.EndsWith("\\") ? taskPath + taskName : $"{taskPath}\\{taskName}";
                string statusText = state switch { 1 => "Disabled", 4 => "Running", 2 => "Queued", _ => "Ready" };
                var item = new ScheduledTaskItem
                {
                    Name = taskName,
                    Path = fullPath,
                    Status = statusText,
                    Trigger = "",
                    Author = author,
                    Enabled = state != 1,
                };
                Classify(item);
                list.Add(item);
            }
        }
        catch { }
        return list;
    }

    private static void Classify(ScheduledTaskItem item)
    {
        if (CautionKeywords.Any(k => item.Path.Contains(k, StringComparison.OrdinalIgnoreCase)))
        {
            item.Risk = TaskRisk.Caution;
            item.Recommendation = Strings.T("Task hệ thống, không nên tắt", "System task, do not disable");
            return;
        }

        if (SafeKeywords.Any(k => item.Path.Contains(k, StringComparison.OrdinalIgnoreCase)))
        {
            item.Risk = TaskRisk.Safe;
            item.Recommendation = Strings.T("Task cập nhật/nền của ứng dụng, có thể tắt an toàn", "App update/background task, safe to disable");
            return;
        }

        item.Risk = TaskRisk.Unknown;
        item.Recommendation = Strings.T("Chưa rõ, kiểm tra trước khi tắt", "Unclassified, review before disabling");
    }

    private static bool IsDisabledStatus(string status) =>
        status.Equals("Disabled", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Vô hiệu hóa", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Đã tắt", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Deaktiviert", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Désactivé", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Deshabilitado", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Disabilitato", StringComparison.OrdinalIgnoreCase);

    public static async Task<bool> SetEnabledAsync(string taskPath, bool enabled)
    {
        string flag = enabled ? "/enable" : "/disable";
        return await Task.Run(() => RunSchtasksWithExit("/change", "/tn", taskPath, flag).ExitCode == 0);
    }

    public static async Task<bool> RunNowAsync(string taskPath)
    {
        return await Task.Run(() => RunSchtasksWithExit("/run", "/tn", taskPath).ExitCode == 0);
    }

    private static string RunSchtasks(params string[] args) => RunSchtasksWithExit(args).Output;

    private static (int ExitCode, string Output) RunSchtasksWithExit(params string[] args)
    {
        try
        {
            var oem = GetOemEncoding();
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = oem,
                StandardErrorEncoding = oem,
            };
            foreach (var a in args) psi.AddArg(a);
            using var p = Process.Start(psi);
            if (p == null) return (-1, "");
            var errTask = p.StandardError.ReadToEndAsync();
            string stdout = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(10000))
            {
                try { p.Kill(); } catch { }
                return (-1, "");
            }
            string stderr = errTask.GetAwaiter().GetResult();
            return (p.ExitCode, string.IsNullOrWhiteSpace(stdout) ? stderr : stdout);
        }
        catch
        {
            return (-1, "");
        }
    }

    private static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        bool inQuotes = false;
        var current = new System.Text.StringBuilder();
        foreach (char c in line)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        fields.Add(current.ToString());
        return fields;
    }

    private static System.Text.Encoding GetOemEncoding()
    {
        try { return System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
        catch { return System.Text.Encoding.Default; }
    }
}
