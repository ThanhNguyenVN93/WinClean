using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class FontEntry
{
    public string Name { get; init; } = "";
    public string FilePath { get; init; } = "";
    public long SizeBytes { get; init; }
    public bool IsDuplicate { get; set; }
    public bool IsProtected { get; init; }
    public RegistryHive Hive { get; init; }
    public string ValueName { get; init; } = "";
}

public static class FontManagerService
{
    private const string FontsSubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";

    private static readonly HashSet<string> ProtectedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "segoeui.ttf", "segoeuib.ttf", "segoeuii.ttf", "segoeuiz.ttf", "segoeuil.ttf", "seguisb.ttf",
        "arial.ttf", "arialbd.ttf", "ariali.ttf", "arialbi.ttf",
        "calibri.ttf", "calibrib.ttf", "calibrii.ttf", "calibriz.ttf",
        "cambria.ttc", "cambriab.ttf",
        "tahoma.ttf", "tahomabd.ttf",
        "times.ttf", "timesbd.ttf", "timesi.ttf", "timesbi.ttf",
        "verdana.ttf", "verdanab.ttf", "verdanai.ttf", "verdanaz.ttf",
        "cour.ttf", "courbd.ttf", "couri.ttf", "courbi.ttf",
        "consola.ttf", "consolab.ttf", "consolai.ttf", "consolaz.ttf",
        "gadugi.ttf", "gadugib.ttf", "malgun.ttf", "malgunbd.ttf",
        "msyh.ttc", "msyhbd.ttc", "simsun.ttc", "mingliu.ttc",
        "symbol.ttf", "wingding.ttf", "marlett.ttf", "holomdl2.ttf",
    };

    public static Task<List<FontEntry>> ScanAsync() => Task.Run(() =>
    {
        var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var entries = new List<FontEntry>();

        ReadFontsFromHive(RegistryHive.LocalMachine, fontsDir, entries);
        ReadFontsFromHive(RegistryHive.CurrentUser, fontsDir, entries);

        var hashGroups = entries
            .Where(e => File.Exists(e.FilePath))
            .GroupBy(e => GetFileHash(e.FilePath))
            .Where(g => g.Count() > 1);

        foreach (var group in hashGroups)
        {
            // Giữ lại bản đầu tiên, các bản còn lại trong cùng nhóm hash đánh dấu trùng lặp (có thể xóa an toàn).
            foreach (var dup in group.Skip(1))
                dup.IsDuplicate = true;
        }

        return entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    });

    private static void ReadFontsFromHive(RegistryHive hive, string fontsDir, List<FontEntry> entries)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var fontsKey = baseKey.OpenSubKey(FontsSubKey);
            if (fontsKey is null) return;

            foreach (var valueName in fontsKey.GetValueNames())
            {
                string data = fontsKey.GetValue(valueName) as string ?? "";
                if (string.IsNullOrWhiteSpace(data)) continue;

                string filePath = Path.IsPathRooted(data) ? data : Path.Combine(fontsDir, data);
                long size = 0;
                try { if (File.Exists(filePath)) size = new FileInfo(filePath).Length; } catch { }

                string fileName = Path.GetFileName(filePath);
                entries.Add(new FontEntry
                {
                    Name = valueName,
                    FilePath = filePath,
                    SizeBytes = size,
                    IsProtected = ProtectedFileNames.Contains(fileName),
                    Hive = hive,
                    ValueName = valueName,
                });
            }
        }
        catch { /* ignore inaccessible hive */ }
    }

    private static string GetFileHash(string path)
    {
        try
        {
            using var md5 = MD5.Create();
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(md5.ComputeHash(stream));
        }
        catch
        {
            return Guid.NewGuid().ToString(); // unique on failure so it's never grouped as a duplicate
        }
    }

    public static bool RemoveFont(FontEntry entry)
    {
        if (entry.IsProtected) return false;
        try
        {
            // Delete the font file first so active GDI/DirectWrite locks don't leave an orphaned file after registry removal.
            if (File.Exists(entry.FilePath)) File.Delete(entry.FilePath);
        }
        catch
        {
            return false;
        }

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(entry.Hive, RegistryView.Default);
            using var fontsKey = baseKey.OpenSubKey(FontsSubKey, true);
            fontsKey?.DeleteValue(entry.ValueName, false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
