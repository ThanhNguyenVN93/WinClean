using System;
using System.IO;
using System.Text.Json;

namespace frm_cleanup.Core;

public sealed class ArchivePrefs
{
    public string Format { get; set; } = "7z";
    public int Level { get; set; } = 5;
    public string Preset { get; set; } = "Custom";
    public bool SolidMode { get; set; } = false;
    public bool EncryptFileNames { get; set; } = false;
    public bool CreateSfx { get; set; } = false;
    public bool ExcludeDev { get; set; } = false;
    public string ExtraExcludes { get; set; } = "";
    public string SplitVolume { get; set; } = "";
    public bool Overwrite { get; set; } = true;
    public bool OpenAfterExtract { get; set; } = true;
    public bool DeleteArchiveAfterExtract { get; set; } = false;
    public bool RunInBackground { get; set; } = false;
    public bool ShutdownAfterDone { get; set; } = false;
    public string LastOutputDir { get; set; } = "";

    private static string PrefsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WinClean",
        "7z-prefs.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static ArchivePrefs Load()
    {
        try
        {
            if (File.Exists(PrefsPath))
            {
                string json = File.ReadAllText(PrefsPath);
                var loaded = JsonSerializer.Deserialize<ArchivePrefs>(json, JsonOpts);
                if (loaded != null) return loaded;
            }
        }
        catch
        {
            // Fallback to defaults if file is missing or corrupted
        }
        return new ArchivePrefs();
    }

    public void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(PrefsPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(this, JsonOpts);
            File.WriteAllText(PrefsPath, json);
        }
        catch
        {
            // Non-fatal
        }
    }
}
