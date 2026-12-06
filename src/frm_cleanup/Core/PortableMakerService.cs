using System.IO.Compression;

namespace frm_cleanup.Core;

public static class PortableMakerService
{
    public static void ExportUsbZip(string outputZipPath)
    {
        var root = AppContext.BaseDirectory;
        if (File.Exists(outputZipPath)) File.Delete(outputZipPath);

        using var zip = ZipFile.Open(outputZipPath, ZipArchiveMode.Create);
        foreach (var f in Directory.EnumerateFiles(root))
        {
            var name = Path.GetFileName(f);
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
                continue;
            zip.CreateEntryFromFile(f, name);
        }

        var settings = PortableConfigService.GetConfigPath();
        if (File.Exists(settings))
            zip.CreateEntryFromFile(settings, Path.Combine("data", "settings.json"));
    }
}
