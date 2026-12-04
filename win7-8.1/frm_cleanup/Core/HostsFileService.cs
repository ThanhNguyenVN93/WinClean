using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace frm_cleanup.Core;

public sealed class HostsEntry
{
    public string Ip { get; set; } = "";
    public string Hostname { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string RawLine { get; set; } = "";
}

/// <summary>Quản lý file hosts (backup/khôi phục an toàn + bật/tắt từng dòng), tham khảo cách làm từ
/// repo Hosts-File-Recovery-Tool của người dùng (atomic write bằng file tạm + File.Replace, tự snapshot
/// trước khi ghi đè, bỏ ReadOnly rồi khôi phục lại, flush DNS sau khi ghi) - rút gọn vì app này luôn chạy
/// Admin sẵn nên không cần tự set ACL riêng cho thư mục backup như bản gốc (vốn dành cho app không elevate).</summary>
public static class HostsFileService
{
    public static string HostsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    public static string BackupDir =>
        Path.Combine(AppDataService.AppDir, "HostsBackups");

    public static string ReadRawContent()
    {
        return File.Exists(HostsPath) ? File.ReadAllText(HostsPath, new UTF8Encoding(false)) : "";
    }

    public static List<HostsEntry> ParseEntries(string content)
    {
        var entries = new List<HostsEntry>();
        foreach (var line in content.Split('\n'))
        {
            string raw = line.TrimEnd('\r');
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;

            bool enabled = !trimmed.StartsWith("#");
            string body = enabled ? trimmed : trimmed.TrimStart('#').Trim();
            if (body.Length == 0) continue;

            var parts = body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue; // dòng comment thường (không phải entry hosts đã tắt)
            if (!System.Net.IPAddress.TryParse(parts[0], out _)) continue;

            entries.Add(new HostsEntry
            {
                Ip = parts[0],
                Hostname = parts[1],
                Enabled = enabled,
                RawLine = raw,
            });
        }
        return entries;
    }

    public static string DefaultHostsContent() =>
        "# Copyright (c) 1993-2009 Microsoft Corp.\r\n" +
        "#\r\n" +
        "# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.\r\n" +
        "#\r\n" +
        "# This file contains the mappings of IP addresses to host names. Each\r\n" +
        "# entry should be kept on an individual line. The IP address should\r\n" +
        "# be placed in the first column followed by the corresponding host name.\r\n" +
        "# The IP address and the host name should be separated by at least one\r\n" +
        "# space.\r\n" +
        "#\r\n" +
        "# Additionally, comments (such as these) may be inserted on individual\r\n" +
        "# lines or following the machine name denoted by a '#' symbol.\r\n" +
        "#\r\n" +
        "# For example:\r\n" +
        "#\r\n" +
        "#      102.54.94.97     rhino.acme.com          # source server\r\n" +
        "#       38.25.63.10     x.acme.com              # x client host\r\n" +
        "\r\n" +
        "# localhost name resolution is handled within DNS itself.\r\n" +
        "#\t127.0.0.1       localhost\r\n" +
        "#\t::1             localhost\r\n";

    public static string Backup(string content, string prefix = "hosts")
    {
        Directory.CreateDirectory(BackupDir);
        string fileName = $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.bak";
        string path = Path.Combine(BackupDir, fileName);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    public static List<string> ListBackups()
    {
        try
        {
            if (!Directory.Exists(BackupDir)) return new List<string>();
            return Directory.GetFiles(BackupDir, "*.bak")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    /// <summary>Ghi nội dung mới vào file hosts an toàn: tự snapshot nội dung hiện tại trước, bỏ ReadOnly,
    /// ghi qua file tạm rồi File.Replace (atomic), khôi phục lại ReadOnly, rồi flush DNS cache.</summary>
    public static void WriteContent(string newContent)
    {
        string currentContent = ReadRawContent();
        if (!string.IsNullOrWhiteSpace(currentContent))
            Backup(currentContent, "autosave_before_write");

        bool wasReadOnly = false;
        try
        {
            if (File.Exists(HostsPath))
            {
                var attrs = File.GetAttributes(HostsPath);
                wasReadOnly = attrs.HasFlag(FileAttributes.ReadOnly);
                if (wasReadOnly) File.SetAttributes(HostsPath, attrs & ~FileAttributes.ReadOnly);
            }

            string dir = Path.GetDirectoryName(HostsPath)!;
            string tempPath = Path.Combine(dir, $"hosts.tmp_{Guid.NewGuid():N}");
            File.WriteAllText(tempPath, newContent, new UTF8Encoding(false));

            try
            {
                if (File.Exists(HostsPath)) File.Replace(tempPath, HostsPath, null);
                else File.Move(tempPath, HostsPath);
            }
            catch
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
                throw;
            }
        }
        finally
        {
            try
            {
                if (wasReadOnly && File.Exists(HostsPath))
                    File.SetAttributes(HostsPath, File.GetAttributes(HostsPath) | FileAttributes.ReadOnly);
            }
            catch { }
        }

        FlushDns();
    }

    public static void FlushDns()
    {
        try
        {
            var psi = new ProcessStartInfo("ipconfig", "/flushdns")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(5000);
        }
        catch { }
    }

    public static string ToFileContent(IEnumerable<HostsEntry> entries, string originalContent)
    {
        // Giữ lại phần comment/header gốc không phải entry IP-hostname, chỉ thay phần entries.
        var headerLines = new List<string>();
        foreach (var line in originalContent.Split('\n'))
        {
            string trimmed = line.TrimEnd('\r').Trim();
            string candidate = trimmed.StartsWith("#") ? trimmed.TrimStart('#').Trim() : trimmed;
            var parts = candidate.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            bool looksLikeEntry = parts.Length >= 2 && System.Net.IPAddress.TryParse(parts[0], out _);
            if (!looksLikeEntry) headerLines.Add(line.TrimEnd('\r'));
        }

        var sb = new StringBuilder();
        foreach (var h in headerLines) sb.Append(h).Append("\r\n");
        foreach (var e in entries)
            sb.Append(e.Enabled ? "" : "# ").Append(e.Ip).Append(' ').Append(e.Hostname).Append("\r\n");

        return sb.ToString();
    }
}
