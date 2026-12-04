using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace frm_cleanup.Core;

public sealed class PrivacyAppEntry
{
    public string Capability { get; init; } = "";
    public string CapabilityDisplay { get; init; } = "";
    public string AppId { get; init; } = "";
    public string AppDisplayName { get; init; } = "";
    public bool IsAllowed { get; init; }
    public bool IsNonPackaged { get; init; }
}

/// <summary>
/// Đọc/sửa quyền riêng tư (Camera, Microphone, Location, Notifications...) của từng app qua registry
/// HKCU\...\CapabilityAccessManager\ConsentStore — đúng dữ liệu mà Settings > Privacy hiển thị.
/// </summary>
public static class PrivacyManagerService
{
    private const string ConsentStoreRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

    private static readonly (string Key, string ViDisplay, string EnDisplay)[] Capabilities =
    {
        ("webcam", "Camera", "Camera"),
        ("microphone", "Microphone", "Microphone"),
        ("location", "Vị trí", "Location"),
        ("userNotificationListener", "Thông báo", "Notifications"),
        ("contacts", "Danh bạ", "Contacts"),
        ("appointments", "Lịch", "Calendar"),
        ("documentsLibrary", "Thư mục Documents", "Documents folder"),
        ("picturesLibrary", "Thư mục Pictures", "Pictures folder"),
        ("videosLibrary", "Thư mục Videos", "Videos folder"),
        ("bluetoothSync", "Bluetooth", "Bluetooth"),
    };

    public static string DisplayNameFor(string capabilityKey)
    {
        foreach (var c in Capabilities)
            if (string.Equals(c.Key, capabilityKey, StringComparison.OrdinalIgnoreCase))
                return Strings.T(c.ViDisplay, c.EnDisplay);
        return capabilityKey;
    }

    public static List<PrivacyAppEntry> GetAllEntries()
    {
        var result = new List<PrivacyAppEntry>();
        using var root = Registry.CurrentUser.OpenSubKey(ConsentStoreRoot);
        if (root == null) return result;

        foreach (var cap in Capabilities)
        {
            using var capKey = root.OpenSubKey(cap.Key);
            if (capKey == null) continue;

            foreach (var appId in capKey.GetSubKeyNames())
            {
                if (string.Equals(appId, "NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    using var nonPackagedKey = capKey.OpenSubKey("NonPackaged");
                    if (nonPackagedKey == null) continue;
                    foreach (var exeId in nonPackagedKey.GetSubKeyNames())
                    {
                        using var exeKey = nonPackagedKey.OpenSubKey(exeId);
                        var value = exeKey?.GetValue("Value") as string;
                        if (value == null) continue;

                        result.Add(new PrivacyAppEntry
                        {
                            Capability = cap.Key,
                            CapabilityDisplay = Strings.T(cap.ViDisplay, cap.EnDisplay),
                            AppId = exeId,
                            AppDisplayName = FriendlyAppName(exeId),
                            IsAllowed = string.Equals(value, "Allow", StringComparison.OrdinalIgnoreCase),
                            IsNonPackaged = true,
                        });
                    }
                    continue;
                }

                using var appKey = capKey.OpenSubKey(appId);
                var val = appKey?.GetValue("Value") as string;
                if (val == null) continue;

                result.Add(new PrivacyAppEntry
                {
                    Capability = cap.Key,
                    CapabilityDisplay = Strings.T(cap.ViDisplay, cap.EnDisplay),
                    AppId = appId,
                    AppDisplayName = FriendlyAppName(appId),
                    IsAllowed = string.Equals(val, "Allow", StringComparison.OrdinalIgnoreCase),
                    IsNonPackaged = false,
                });
            }
        }

        return result;
    }

    private static string FriendlyAppName(string rawId)
    {
        // NonPackaged exe path (delimited by '#' or '\') -> extract file name before checking '_'
        if (rawId.Contains('\\') || rawId.Contains('#'))
        {
            string path = rawId.Replace('#', '\\');
            try
            {
                string file = System.IO.Path.GetFileName(path);
                return string.IsNullOrWhiteSpace(file) ? rawId : file;
            }
            catch { return rawId; }
        }

        // App package id kiểu "Microsoft.WindowsCamera_8wekyb3d8bbwe" -> lấy phần trước dấu "_"
        int underscoreIdx = rawId.IndexOf('_');
        string name = underscoreIdx > 0 ? rawId[..underscoreIdx] : rawId;
        return string.IsNullOrWhiteSpace(name) ? rawId : name;
    }

    public static bool SetAllowed(PrivacyAppEntry entry, bool allow)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(ConsentStoreRoot, writable: true);
            using var capKey = root?.OpenSubKey(entry.Capability, writable: true);
            using var nonPackagedKey = entry.IsNonPackaged ? capKey?.OpenSubKey("NonPackaged", writable: true) : null;
            using var appKey = entry.IsNonPackaged
                ? nonPackagedKey?.OpenSubKey(entry.AppId, writable: true)
                : capKey?.OpenSubKey(entry.AppId, writable: true);

            if (appKey == null) return false;
            appKey.SetValue("Value", allow ? "Allow" : "Deny", RegistryValueKind.String);
            return true;
        }
        catch { return false; }
    }

    public static void OpenPrivacySettings(string capabilityKey)
    {
        string page = capabilityKey.ToLowerInvariant() switch
        {
            "usernotificationlistener" => "notifications",
            "appointments" => "calendar",
            "documentslibrary" => "documents",
            "pictureslibrary" => "pictures",
            "videoslibrary" => "videos",
            "bluetoothsync" => "radios",
            var k => k,
        };
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"ms-settings:privacy-{page}")
            {
                UseShellExecute = true,
            });
        }
        catch { }
    }
}
