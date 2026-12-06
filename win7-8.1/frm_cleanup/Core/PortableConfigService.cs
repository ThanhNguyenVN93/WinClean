using System.Text.Json;

namespace frm_cleanup.Core;

public sealed class PortableConfigData
{
    public string Language { get; set; } = "vi";
    public string Theme { get; set; } = "dark";
    public bool PortableMode { get; set; } = true;
}

public static class PortableConfigService
{
    public static string GetConfigPath()
        => Path.Combine(AppContext.BaseDirectory, "data", "settings.json");

    public static PortableConfigData Load()
    {
        var path = GetConfigPath();
        if (!File.Exists(path)) return new PortableConfigData();
        try
        {
            return JsonSerializer.Deserialize<PortableConfigData>(File.ReadAllText(path)) ?? new PortableConfigData();
        }
        catch
        {
            return new PortableConfigData();
        }
    }

    public static void Save(PortableConfigData data)
    {
        var path = GetConfigPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
    }
}
