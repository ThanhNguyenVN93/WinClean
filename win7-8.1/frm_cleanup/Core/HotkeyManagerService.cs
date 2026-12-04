using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace frm_cleanup.Core;

public sealed class HotkeyEntry
{
    public string Hotkey { get; set; } = "";
    public string Target { get; set; } = "";
    public string Source { get; set; } = "";
}

/// <summary>Dò các hotkey toàn cục đang tồn tại trên máy. LƯU Ý QUAN TRỌNG: Windows không cung cấp API công
/// khai để liệt kê các hotkey mà tiến trình khác tự đăng ký qua RegisterHotKey (vd Alt+Space của một app AI
/// nào đó) - không có "bảng trung tâm" nào lưu việc này ở tầng hệ điều hành. Vì vậy đây chỉ là bản dò tốt nhất
/// có thể (best-effort), gồm 2 nguồn có API/định dạng file công khai, đã biết rõ:
///  1. Hotkey gán trên shortcut (.lnk) ở Desktop/Start Menu qua IShellLink.GetHotkey - nhiều app gán hotkey
///     kiểu này (hộp thoại Properties > Shortcut key).
///  2. File settings.json của từng module PowerToys (Microsoft, mã nguồn mở, định dạng ổn định) - nơi nhiều
///     người dùng Windows cấu hình hotkey kiểu Alt+Space, Win+Shift+... .
/// Các app tự đăng ký hotkey ở tầng code riêng (không qua 2 cách trên) sẽ KHÔNG xuất hiện ở đây.</summary>
public static class HotkeyManagerService
{
    public static Task<List<HotkeyEntry>> ScanAsync() => Task.Run(() =>
    {
        var result = new List<HotkeyEntry>
        {
            new HotkeyEntry { Hotkey = "Ctrl+Alt+H", Target = "WinClean - " + Strings.T("Lịch sử Clipboard", "Clipboard History"), Source = "WinClean" },
        };

        result.AddRange(SafeScan(ScanShortcutHotkeys));
        result.AddRange(SafeScan(ScanPowerToysHotkeys));

        return result
            .OrderBy(e => e.Source)
            .ThenBy(e => e.Hotkey)
            .ToList();
    });

    private static List<HotkeyEntry> SafeScan(Func<List<HotkeyEntry>> scan)
    {
        try { return scan(); }
        catch { return new List<HotkeyEntry>(); }
    }

    // ---- Nguồn 1: hotkey gán trên shortcut (.lnk) ----

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
    }

    private static List<HotkeyEntry> ScanShortcutHotkeys()
    {
        var results = new List<HotkeyEntry>();

        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
        }.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct();

        foreach (var dir in dirs)
        {
            foreach (var file in AppDataService.SafeEnumerateFiles(dir, "*.lnk"))
            {
                try
                {
                    var link = (IShellLinkW)new ShellLinkCoClass();
                    short raw;
                    try
                    {
                        ((IPersistFile)link).Load(file, 0);
                        link.GetHotkey(out raw);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(link);
                    }

                    if (raw == 0) continue;
                    string combo = DecodeShortcutHotkey((ushort)raw);
                    if (combo == "") continue;

                    results.Add(new HotkeyEntry
                    {
                        Hotkey = combo,
                        Target = Path.GetFileNameWithoutExtension(file),
                        Source = Strings.T("Shortcut (.lnk)", "Shortcut (.lnk)"),
                    });
                }
                catch { /* shortcut hỏng hoặc không đọc được - bỏ qua */ }
            }
        }

        return results;
    }

    private static string DecodeShortcutHotkey(ushort value)
    {
        byte vk = (byte)(value & 0xFF);
        byte mod = (byte)((value >> 8) & 0xFF);
        if (vk == 0) return "";

        var parts = new List<string>();
        if ((mod & 0x02) != 0) parts.Add("Ctrl");
        if ((mod & 0x04) != 0) parts.Add("Alt");
        if ((mod & 0x01) != 0) parts.Add("Shift");
        parts.Add(VkToString(vk));
        return string.Join("+", parts);
    }

    private static string VkToString(int vk)
    {
        try
        {
            var key = (Keys)vk;
            return key.ToString();
        }
        catch { return $"VK_{vk:X2}"; }
    }

    // ---- Nguồn 2: hotkey của từng module PowerToys (settings.json) ----

    private static List<HotkeyEntry> ScanPowerToysHotkeys()
    {
        var results = new List<HotkeyEntry>();
        string ptDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys");
        if (!Directory.Exists(ptDir)) return results;

        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(ptDir, "settings.json", SearchOption.AllDirectories); }
        catch { return results; }

        foreach (var file in files)
        {
            try
            {
                string moduleName = new DirectoryInfo(Path.GetDirectoryName(file)!).Name;
                var json = File.ReadAllText(file);
                using var doc = JsonDocument.Parse(json);
                CollectHotkeysFromJson(doc.RootElement, moduleName, results);
            }
            catch { /* file hỏng hoặc phiên bản PowerToys đổi cấu trúc - bỏ qua file này */ }
        }

        return results;
    }

    private static void CollectHotkeysFromJson(JsonElement element, string moduleName, List<HotkeyEntry> results)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (TryDecodePowerToysHotkeyObject(element, out string combo))
            {
                results.Add(new HotkeyEntry { Hotkey = combo, Target = "PowerToys - " + moduleName, Source = "PowerToys" });
            }

            foreach (var prop in element.EnumerateObject())
                CollectHotkeysFromJson(prop.Value, moduleName, results);
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectHotkeysFromJson(item, moduleName, results);
        }
    }

    private static bool TryDecodePowerToysHotkeyObject(JsonElement obj, out string combo)
    {
        combo = "";
        if (!obj.TryGetProperty("code", out var codeEl) || codeEl.ValueKind != JsonValueKind.Number)
            return false;
        if (!(obj.TryGetProperty("win", out _) || obj.TryGetProperty("ctrl", out _) || obj.TryGetProperty("alt", out _) || obj.TryGetProperty("shift", out _)))
            return false;

        bool win = obj.TryGetProperty("win", out var w) && w.ValueKind == JsonValueKind.True;
        bool ctrl = obj.TryGetProperty("ctrl", out var c) && c.ValueKind == JsonValueKind.True;
        bool alt = obj.TryGetProperty("alt", out var a) && a.ValueKind == JsonValueKind.True;
        bool shift = obj.TryGetProperty("shift", out var s) && s.ValueKind == JsonValueKind.True;
        int code = codeEl.GetInt32();
        if (!win && !ctrl && !alt && !shift) return false;
        if (code == 0) return false;

        string keyName = obj.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String
            ? k.GetString() ?? VkToString(code)
            : VkToString(code);

        var parts = new List<string>();
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        parts.Add(keyName);
        combo = string.Join("+", parts);
        return true;
    }
}
