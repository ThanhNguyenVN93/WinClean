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
        var result = new List<ScheduledTaskItem>();
        string csv = RunSchtasks("/query /fo CSV /v");
        if (string.IsNullOrWhiteSpace(csv)) return result;

        var lines = csv.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count < 2) return result;

        var header = ParseCsvLine(lines[0]);
        int idxFolder = header.FindIndex(h => h.Equals("TaskName", StringComparison.OrdinalIgnoreCase));
        int idxStatus = header.FindIndex(h => h.Equals("Status", StringComparison.OrdinalIgnoreCase));
        int idxAuthor = header.FindIndex(h => h.Equals("Author", StringComparison.OrdinalIgnoreCase));
        int idxTrigger = header.FindIndex(h => h.Equals("Schedule Type", StringComparison.OrdinalIgnoreCase));
        if (idxFolder < 0) return result;

        var seen = new HashSet<string>();
        foreach (var line in lines.Skip(1))
        {
            var cols = ParseCsvLine(line);
            if (cols.Count <= idxFolder) continue;
            string fullPath = cols[idxFolder];
            if (string.IsNullOrWhiteSpace(fullPath) || fullPath == "TaskName") continue;
            if (!seen.Add(fullPath)) continue;

            string name = fullPath.Contains('\\') ? fullPath[(fullPath.LastIndexOf('\\') + 1)..] : fullPath;
            string status = idxStatus >= 0 && cols.Count > idxStatus ? cols[idxStatus] : "";
            string author = idxAuthor >= 0 && cols.Count > idxAuthor ? cols[idxAuthor] : "";
            string trigger = idxTrigger >= 0 && cols.Count > idxTrigger ? cols[idxTrigger] : "";
            bool enabled = !status.Equals("Disabled", StringComparison.OrdinalIgnoreCase);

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

    public static async Task<bool> SetEnabledAsync(string taskPath, bool enabled)
    {
        string flag = enabled ? "/enable" : "/disable";
        string output = await Task.Run(() => RunSchtasks($"/change /tn \"{taskPath}\" {flag}"));
        return !output.Contains("ERROR", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<bool> RunNowAsync(string taskPath)
    {
        string output = await Task.Run(() => RunSchtasks($"/run /tn \"{taskPath}\""));
        return !output.Contains("ERROR", StringComparison.OrdinalIgnoreCase);
    }

    private static string RunSchtasks(string args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            using var p = Process.Start(psi);
            if (p == null) return "";
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            return string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
        }
        catch
        {
            return "";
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
}
