using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class BrowserExtensionItem
{
    public string BrowserName { get; init; } = "";
    public string[] ProcessNames { get; init; } = Array.Empty<string>();
    public string ProfileName { get; init; } = "";
    public string ProfilePath { get; init; } = "";
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string ExtensionDir { get; init; } = "";
    public long SizeBytes { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>Quét extension đã cài trên các trình duyệt Chromium (Chrome/Edge/Brave), đọc tên/phiên bản
/// từ manifest.json và dung lượng thư mục, để người dùng tìm và gỡ extension nặng/không dùng tới.
/// Chỉ hỗ trợ trình duyệt nền Chromium vì Firefox lưu extension dưới dạng .xpi đóng gói, không có
/// cấu trúc thư mục rõ ràng để quét dung lượng theo cùng cách.</summary>
public static class BrowserExtensionService
{
    private static readonly (string Name, string RelativeUserDataPath, string[] ProcessNames)[] ChromiumBrowsers =
    {
        ("Google Chrome", @"Google\Chrome\User Data", new[] { "chrome" }),
        ("Microsoft Edge", @"Microsoft\Edge\User Data", new[] { "msedge" }),
        ("Brave", @"BraveSoftware\Brave-Browser\User Data", new[] { "brave" }),
    };

    // Extension nội bộ do Chromium tự cài (PDF viewer, Web Store, v.v.) - luôn ẩn đi vì không thể gỡ
    // và gỡ nhầm có thể làm hỏng chức năng cơ bản của trình duyệt.
    private static readonly HashSet<string> BuiltInIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "mhjfbmdgcfjbbpaeojofohoefgiehjai", // Chrome PDF Viewer
        "nmmhkkegccagdldgiimedpiccmgmieda", // Chrome PDF Viewer (legacy)
        "neajdppkdcdipfabeoofebfddakdcjhd", // Google Network Speech
        "ghbmnnjooekpmoecnnnilnnbdlolhkhi", // Google Docs Offline
        "jflookgnkcckhobaglndicnbbgbonegd", // Google ChromeOS extension
        "jmjflgjpcpepeafmmgdpfkogkghcpiha", // WebStore
        "pkedcjkdefgpdelpbcmbmeomcjbeemfm", // Edge Collections / internal
        "ahfgeienlihckogmohjhadlkjgocpleb", // Microsoft Web Store internal
    };

    public static Task<List<BrowserExtensionItem>> ScanAsync()
    {
        return Task.Run(() =>
        {
            var result = new List<BrowserExtensionItem>();
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            foreach (var (name, relPath, procNames) in ChromiumBrowsers)
            {
                string userData = Path.Combine(localApp, relPath);
                if (!Directory.Exists(userData)) continue;

                var profileDirs = new List<string>();
                if (Directory.Exists(Path.Combine(userData, "Default"))) profileDirs.Add(Path.Combine(userData, "Default"));
                try { profileDirs.AddRange(Directory.EnumerateDirectories(userData, "Profile *")); } catch { }

                foreach (var profileDir in profileDirs)
                {
                    string extensionsRoot = Path.Combine(profileDir, "Extensions");
                    if (!Directory.Exists(extensionsRoot)) continue;

                    var disabledIds = ReadDisabledIds(profileDir);
                    string profileName = Path.GetFileName(profileDir);

                    foreach (var extDir in SafeEnumerateDirectories(extensionsRoot))
                    {
                        string id = Path.GetFileName(extDir);
                        if (BuiltInIds.Contains(id)) continue;

                        var versionDirs = SafeEnumerateDirectories(extDir).ToList();
                        if (versionDirs.Count == 0) continue;

                        // Có thể có nhiều version cũ còn sót lại - lấy bản mới nhất theo tên thư mục.
                        string versionDir = versionDirs.OrderByDescending(d => Path.GetFileName(d)).First();
                        var (extName, version) = ReadManifest(versionDir, id);
                        if (string.IsNullOrWhiteSpace(extName)) continue;

                        long size = GetDirSize(extDir);

                        result.Add(new BrowserExtensionItem
                        {
                            BrowserName = name,
                            ProcessNames = procNames,
                            ProfileName = profileName,
                            ProfilePath = profileDir,
                            Id = id,
                            Name = extName,
                            Version = version,
                            ExtensionDir = extDir,
                            SizeBytes = size,
                            Enabled = !disabledIds.Contains(id),
                        });
                    }
                }
            }

            return result.OrderByDescending(i => i.SizeBytes).ToList();
        });
    }

    private static (string Name, string Version) ReadManifest(string versionDir, string id)
    {
        try
        {
            string manifestPath = Path.Combine(versionDir, "manifest.json");
            if (!File.Exists(manifestPath)) return ("", "");

            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = doc.RootElement;
            string version = root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            string name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";

            // Tên dạng "__MSG_extName__" nghĩa là tên thực nằm trong file i18n _locales/*/messages.json.
            if (name.StartsWith("__MSG_") && name.EndsWith("__"))
            {
                string key = name[6..^2];
                string? localized = TryReadLocalizedName(versionDir, key);
                if (!string.IsNullOrWhiteSpace(localized)) name = localized!;
                else name = id; // fallback hiển thị ID thay vì chuỗi placeholder khó hiểu
            }

            return (name, version);
        }
        catch
        {
            return ("", "");
        }
    }

    private static string? TryReadLocalizedName(string versionDir, string key)
    {
        try
        {
            string localesDir = Path.Combine(versionDir, "_locales");
            if (!Directory.Exists(localesDir)) return null;

            string[] preferred = { "en", "en_US", "vi" };
            var dirs = preferred.Select(p => Path.Combine(localesDir, p)).Where(Directory.Exists)
                .Concat(Directory.EnumerateDirectories(localesDir));

            foreach (var dir in dirs)
            {
                string msgPath = Path.Combine(dir, "messages.json");
                if (!File.Exists(msgPath)) continue;

                using var doc = JsonDocument.Parse(File.ReadAllText(msgPath));
                if (doc.RootElement.TryGetProperty(key, out var entry) &&
                    entry.TryGetProperty("message", out var msg))
                    return msg.GetString();
            }
        }
        catch { }
        return null;
    }

    private static HashSet<string> ReadDisabledIds(string profileDir)
    {
        var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fileName in new[] { "Preferences", "Secure Preferences" })
        {
            try
            {
                string path = Path.Combine(profileDir, fileName);
                if (!File.Exists(path)) continue;

                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("extensions", out var ext)) continue;
                if (!ext.TryGetProperty("settings", out var settings)) continue;

                foreach (var prop in settings.EnumerateObject())
                {
                    if (prop.Value.TryGetProperty("state", out var state) && state.GetInt32() == 0)
                        disabled.Add(prop.Name);
                }
            }
            catch { }
        }
        return disabled;
    }

    /// <summary>Gỡ extension: xoá entry trong Preferences/Secure Preferences + xoá thư mục extension.
    /// Yêu cầu trình duyệt đã đóng (gọi IsBrowserRunning/CloseBrowser trước, giống BrowserCleanerService).</summary>
    public static bool Remove(BrowserExtensionItem item)
    {
        try
        {
            foreach (var fileName in new[] { "Preferences", "Secure Preferences" })
            {
                string path = Path.Combine(item.ProfilePath, fileName);
                if (!File.Exists(path)) continue;
                RemoveExtensionEntry(path, item.Id);
            }

            if (Directory.Exists(item.ExtensionDir))
                Directory.Delete(item.ExtensionDir, recursive: true);

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void RemoveExtensionEntry(string prefsPath, string extensionId)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(prefsPath));
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteWithoutExtension(doc.RootElement, writer, extensionId);
            }
            File.WriteAllBytes(prefsPath, stream.ToArray());
        }
        catch { }
    }

    private static void WriteWithoutExtension(JsonElement element, Utf8JsonWriter writer, string extensionId)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var prop in element.EnumerateObject())
            {
                if (prop.NameEquals(extensionId)) continue; // dùng cho extensions.settings.<id>
                writer.WritePropertyName(prop.Name);
                WriteWithoutExtension(prop.Value, writer, extensionId);
            }
            writer.WriteEndObject();
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (var item in element.EnumerateArray())
                WriteWithoutExtension(item, writer, extensionId);
            writer.WriteEndArray();
        }
        else
        {
            element.WriteTo(writer);
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string path)
    {
        try { return Directory.EnumerateDirectories(path); } catch { return Enumerable.Empty<string>(); }
    }

    private static long GetDirSize(string path)
    {
        try
        {
            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
        }
        catch
        {
            return 0;
        }
    }
}
