using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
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
        string output = RunNetsh("advfirewall firewall show rule name=all");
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

    public static async Task<bool> SetEnabledAsync(string ruleName, bool enabled)
    {
        string output = await Task.Run(() =>
            RunNetsh($"advfirewall firewall set rule name=\"{EscapeArg(ruleName)}\" new enable={(enabled ? "yes" : "no")}"));
        return !output.Contains("No rules match", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Sửa chi tiết 1 rule đã có (giao thức/cổng/hành động) - dùng cho chỉnh sửa nâng cao,
    /// không đổi tên hay chiều (direction) vì netsh "set rule" không hỗ trợ đổi 2 thứ đó.</summary>
    public static async Task<bool> UpdateRuleAsync(string ruleName, string protocol, string localPort, string remotePort, string action)
    {
        string output = await Task.Run(() =>
            RunNetsh($"advfirewall firewall set rule name=\"{EscapeArg(ruleName)}\" new protocol={protocol} localport={localPort} remoteport={remotePort} action={action}"));
        return output.Contains("Ok.", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<bool> DeleteRuleAsync(string ruleName)
    {
        string output = await Task.Run(() =>
            RunNetsh($"advfirewall firewall delete rule name=\"{EscapeArg(ruleName)}\""));
        return !output.Contains("No rules match", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Thêm rule cho phép hoặc chặn 1 chương trình (áp dụng cả In lẫn Out để chắc chắn có hiệu lực).</summary>
    public static async Task<bool> AddProgramRuleAsync(string ruleName, string programPath, bool allow)
    {
        string action = allow ? "allow" : "block";
        bool okIn = await Task.Run(() =>
            RunNetsh($"advfirewall firewall add rule name=\"{EscapeArg(ruleName)} (In)\" dir=in action={action} program=\"{EscapeArg(programPath)}\" enable=yes")
                .Contains("Ok.", StringComparison.OrdinalIgnoreCase));
        bool okOut = await Task.Run(() =>
            RunNetsh($"advfirewall firewall add rule name=\"{EscapeArg(ruleName)} (Out)\" dir=out action={action} program=\"{EscapeArg(programPath)}\" enable=yes")
                .Contains("Ok.", StringComparison.OrdinalIgnoreCase));
        return okIn && okOut;
    }

    public static Dictionary<FirewallProfile, bool> GetProfileStates()
    {
        string output = RunNetsh("advfirewall show allprofiles state");
        var result = new Dictionary<FirewallProfile, bool>();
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
        string output = RunNetsh($"advfirewall set {profileArg} state {(on ? "on" : "off")}");
        return output.Contains("Ok.", StringComparison.OrdinalIgnoreCase);
    }

    private static string EscapeArg(string value) => value.Replace("\"", "'");

    private static string RunNetsh(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh.exe",
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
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
}
