using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class FirewallRuleItem
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
    public string Direction { get; set; } = "";
    public string Profiles { get; set; } = "";
    public string Protocol { get; set; } = "";
    public string LocalPort { get; set; } = "";
    public string RemotePort { get; set; } = "";
    public string Action { get; set; } = "";
}

public enum FirewallProfile { Domain, Private, Public }

/// <summary>Quản lý tối giản Windows Firewall qua netsh advfirewall (không cần cài thêm gì, hoạt động
/// trên mọi bản Windows có sẵn netsh). Đủ cho nhu cầu cơ bản: xem/bật/tắt/xoá rule, thêm rule chặn/cho
/// phép 1 chương trình, và bật/tắt firewall theo từng profile - không thay thế toàn bộ Windows Defender
/// Firewall nâng cao (đó là việc của Windows, không phải việc của app dọn dẹp).</summary>
public static class FirewallService
{
    public static Task<List<FirewallRuleItem>> GetRulesAsync() => Task.Run(() =>
    {
        var psRules = TryGetRulesViaPowerShell();
        if (psRules.Count > 0)
        {
            return psRules
                .Where(r => !string.IsNullOrWhiteSpace(r.Name))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        string output = RunNetsh("advfirewall", "firewall", "show", "rule", "name=all").Output;
        var rules = new List<FirewallRuleItem>();
        FirewallRuleItem? current = null;

        foreach (var rawLine in output.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.StartsWith("Rule Name:"))
            {
                if (current != null) rules.Add(current);
                current = new FirewallRuleItem { Name = line["Rule Name:".Length..].Trim() };
                continue;
            }
            if (current == null) continue;

            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string key = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();

            switch (key)
            {
                case "Enabled": current.Enabled = value.Equals("Yes", StringComparison.OrdinalIgnoreCase); break;
                case "Direction": current.Direction = value; break;
                case "Profiles": current.Profiles = value; break;
                case "Protocol": current.Protocol = value; break;
                case "LocalPort": current.LocalPort = value; break;
                case "RemotePort": current.RemotePort = value; break;
                case "Action": current.Action = value; break;
            }
        }
        if (current != null) rules.Add(current);

        return rules
            .Where(r => !string.IsNullOrWhiteSpace(r.Name))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    });

    private static List<FirewallRuleItem> TryGetRulesViaPowerShell()
    {
        var rules = new List<FirewallRuleItem>();
        try
        {
            const string script = "$pf=@{}; Get-NetFirewallPortFilter -ErrorAction Stop | ForEach-Object { $pf[$_.InstanceID]=$_.Protocol+'|'+($_.LocalPort -join ',')+'|'+($_.RemotePort -join ',') }; Get-NetFirewallRule | Select-Object DisplayName,Name,@{N='En';E={[int]$_.Enabled}},@{N='Dir';E={[int]$_.Direction}},@{N='Prof';E={[int]$_.Profile}},@{N='Act';E={[int]$_.Action}},@{N='Pf';E={$pf[$_.InstanceID]}} | ConvertTo-Json -Compress";
            string json = RunPowerShell(script);
            if (string.IsNullOrWhiteSpace(json)) return rules;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Null) return rules;
            foreach (var el in root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : Enumerable.Repeat(root, 1))
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                string displayName = el.TryGetProperty("DisplayName", out var dn) ? dn.GetString() ?? "" : "";
                string name = el.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
                string ruleName = string.IsNullOrWhiteSpace(displayName) ? name : displayName;
                if (string.IsNullOrWhiteSpace(ruleName)) continue;

                int en = el.TryGetProperty("En", out var eProp) && eProp.ValueKind == JsonValueKind.Number ? eProp.GetInt32() : 2;
                int dir = el.TryGetProperty("Dir", out var dProp) && dProp.ValueKind == JsonValueKind.Number ? dProp.GetInt32() : 1;
                int prof = el.TryGetProperty("Prof", out var pProp) && pProp.ValueKind == JsonValueKind.Number ? pProp.GetInt32() : 0;
                int act = el.TryGetProperty("Act", out var aProp) && aProp.ValueKind == JsonValueKind.Number ? aProp.GetInt32() : 2;
                string pfRaw = el.TryGetProperty("Pf", out var pfProp) && pfProp.ValueKind == JsonValueKind.String ? pfProp.GetString() ?? "" : "";
                var pfParts = pfRaw.Split('|');

                rules.Add(new FirewallRuleItem
                {
                    Name = ruleName,
                    Enabled = en == 1,
                    Direction = dir == 2 ? "Out" : "In",
                    Profiles = FormatProfiles(prof),
                    Protocol = pfParts.Length > 0 ? pfParts[0] : "",
                    LocalPort = pfParts.Length > 1 ? pfParts[1] : "",
                    RemotePort = pfParts.Length > 2 ? pfParts[2] : "",
                    Action = act == 4 ? "Block" : "Allow",
                });
            }
        }
        catch { }
        return rules;
    }

    private static string FormatProfiles(int flags)
    {
        if (flags == 0 || flags == 2147483647) return "Any";
        var parts = new List<string>();
        if ((flags & 1) != 0) parts.Add("Domain");
        if ((flags & 2) != 0) parts.Add("Private");
        if ((flags & 4) != 0) parts.Add("Public");
        return parts.Count > 0 ? string.Join(", ", parts) : "Any";
    }

    public static async Task<bool> SetEnabledAsync(string ruleName, bool enabled)
    {
        return await Task.Run(() =>
            RunNetsh("advfirewall", "firewall", "set", "rule", $"name={ruleName}", "new", $"enable={(enabled ? "yes" : "no")}").ExitCode == 0);
    }

    /// <summary>Sửa chi tiết 1 rule đã có (giao thức/cổng/hành động) - dùng cho chỉnh sửa nâng cao,
    /// không đổi tên hay chiều (direction) vì netsh "set rule" không hỗ trợ đổi 2 thứ đó.</summary>
    public static async Task<bool> UpdateRuleAsync(string ruleName, string protocol, string localPort, string remotePort, string action)
    {
        return await Task.Run(() =>
            RunNetsh("advfirewall", "firewall", "set", "rule", $"name={ruleName}", "new",
                $"protocol={protocol}", $"localport={localPort}", $"remoteport={remotePort}", $"action={action}").ExitCode == 0);
    }

    public static async Task<bool> DeleteRuleAsync(string ruleName)
    {
        return await Task.Run(() =>
            RunNetsh("advfirewall", "firewall", "delete", "rule", $"name={ruleName}").ExitCode == 0);
    }

    /// <summary>Thêm rule cho phép hoặc chặn 1 chương trình (áp dụng cả In lẫn Out để chắc chắn có hiệu lực).</summary>
    public static async Task<bool> AddProgramRuleAsync(string ruleName, string programPath, bool allow)
    {
        string action = allow ? "allow" : "block";
        bool okIn = await Task.Run(() =>
            RunNetsh("advfirewall", "firewall", "add", "rule", $"name={ruleName} (In)", "dir=in", $"action={action}", $"program={programPath}", "enable=yes").ExitCode == 0);
        bool okOut = await Task.Run(() =>
            RunNetsh("advfirewall", "firewall", "add", "rule", $"name={ruleName} (Out)", "dir=out", $"action={action}", $"program={programPath}", "enable=yes").ExitCode == 0);
        return okIn && okOut;
    }

    public static Dictionary<FirewallProfile, bool> GetProfileStates()
    {
        var result = new Dictionary<FirewallProfile, bool>();
        try
        {
            string json = RunPowerShell("Get-NetFirewallProfile | Select-Object Name,@{N='En';E={[int]$_.Enabled -eq 1}} | ConvertTo-Json -Compress");
            if (!string.IsNullOrWhiteSpace(json))
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Null)
                {
                    foreach (var el in root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : Enumerable.Repeat(root, 1))
                    {
                        if (el.ValueKind != JsonValueKind.Object) continue;
                        string name = el.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
                        bool on = el.TryGetProperty("En", out var eProp) && eProp.ValueKind == JsonValueKind.True;
                        if (name.Equals("Domain", StringComparison.OrdinalIgnoreCase)) result[FirewallProfile.Domain] = on;
                        else if (name.Equals("Private", StringComparison.OrdinalIgnoreCase)) result[FirewallProfile.Private] = on;
                        else if (name.Equals("Public", StringComparison.OrdinalIgnoreCase)) result[FirewallProfile.Public] = on;
                    }
                }
                if (result.Count > 0) return result;
            }
        }
        catch { }

        string output = RunNetsh("advfirewall", "show", "allprofiles", "state").Output;
        FirewallProfile? current = null;

        foreach (var rawLine in output.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.StartsWith("Domain Profile", StringComparison.OrdinalIgnoreCase)) current = FirewallProfile.Domain;
            else if (line.StartsWith("Private Profile", StringComparison.OrdinalIgnoreCase)) current = FirewallProfile.Private;
            else if (line.StartsWith("Public Profile", StringComparison.OrdinalIgnoreCase)) current = FirewallProfile.Public;
            else if (current != null && line.StartsWith("State", StringComparison.OrdinalIgnoreCase))
            {
                bool on = line.Contains("ON", StringComparison.OrdinalIgnoreCase);
                result[current.Value] = on;
                current = null;
            }
        }
        return result;
    }

    public static bool SetProfileState(FirewallProfile profile, bool on)
    {
        string profileArg = profile switch
        {
            FirewallProfile.Domain => "domainprofile",
            FirewallProfile.Private => "privateprofile",
            _ => "publicprofile",
        };
        return RunNetsh("advfirewall", "set", profileArg, "state", on ? "on" : "off").ExitCode == 0;
    }

    private static string RunPowerShell(string script)
    {
        try
        {
            string fullScript = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " + script;
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(fullScript));
            var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi);
            if (p == null) return "";
            var errTask = p.StandardError.ReadToEndAsync();
            string stdout = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return ""; }
            _ = errTask.GetAwaiter().GetResult();
            return p.ExitCode == 0 ? stdout : "";
        }
        catch { return ""; }
    }

    private static (int ExitCode, string Output) RunNetsh(params string[] arguments)
    {
        try
        {
            var oem = GetOemEncoding();
            var psi = new ProcessStartInfo
            {
                FileName = "netsh.exe",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = oem,
                StandardErrorEncoding = oem,
            };
            foreach (var a in arguments) psi.AddArg(a);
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

    private static Encoding GetOemEncoding()
    {
        try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
        catch { return Encoding.Default; }
    }
}
