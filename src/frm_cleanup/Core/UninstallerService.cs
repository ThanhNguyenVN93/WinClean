using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public enum InstalledAppType
{
    Win32,
    Msi,
    Msix,
    ClickOnce,
    Game,
    Scoop,
    Chocolatey,
    WinGet,
}

public sealed class InstalledAppInfo
{
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string Publisher { get; init; } = "";
    public DateTime? InstallDate { get; init; }
    public long EstimatedSizeKb { get; init; }
    public string UninstallString { get; init; } = "";
    public string QuietUninstallString { get; init; } = "";
    public string InstallLocation { get; init; } = "";
    public string RegistryKeyPath { get; init; } = "";
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
    public InstalledAppType AppType { get; init; } = InstalledAppType.Win32;
    public string TypeLabel { get; init; } = "Win32";
    public string PackageFullName { get; init; } = "";
    public string PackageFamilyName { get; init; } = "";
}

public sealed class LeftoverItem
{
    public string Path { get; init; } = "";
    public bool IsRegistry { get; init; }
    public bool IsFile { get; init; }
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
}

public static class UninstallerService
{
    private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool MoveFileEx(string lpExistingFileName, string? lpNewFileName, uint dwFlags);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, uint cchOutBuf, IntPtr ppvReserved);

    private const uint MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

    // --- Restart Manager: tìm và đóng tiến trình đang khóa file, giống cách LockHunter/IObit Unlocker hoạt động ---
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames,
        uint nApplications, IntPtr rgApplications, uint nServices, string[] rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps, out uint lpdwRebootReasons);

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "csrss", "wininit", "winlogon", "smss", "services", "lsass", "explorer",
    };

    /// <summary>Tìm các tiến trình đang giữ file, đóng chúng, rồi thử xóa lại ngay (không cần công cụ bên thứ 3).</summary>
    private static bool TryUnlockAndDelete(string filePath)
    {
        if (!File.Exists(filePath)) return true;

        try
        {
            if (RmStartSession(out uint session, 0, Guid.NewGuid().ToString("N")[..20]) != 0)
                return false;

            try
            {
                var files = new[] { filePath };
                if (RmRegisterResources(session, 1, files, 0, IntPtr.Zero, 0, Array.Empty<string>()) != 0)
                    return false;

                uint pnProcInfo = 0;
                RmGetList(session, out uint needed, ref pnProcInfo, null, out _);
                if (needed == 0) return false;

                var infos = new RM_PROCESS_INFO[needed];
                pnProcInfo = needed;
                if (RmGetList(session, out _, ref pnProcInfo, infos, out _) != 0)
                    return false;

                int currentPid = Environment.ProcessId;
                for (int i = 0; i < pnProcInfo; i++)
                {
                    int pid = infos[i].Process.dwProcessId;
                    if (pid == currentPid) continue;
                    try
                    {
                        using var proc = Process.GetProcessById(pid);
                        if (ProtectedProcessNames.Contains(proc.ProcessName)) continue;
                        proc.Kill();
                        proc.WaitForExit(3000);
                    }
                    catch
                    {
                        // process already gone, or access denied — ignore and try deleting anyway
                    }
                }
            }
            finally
            {
                RmEndSession(session);
            }

            try
            {
                File.Delete(filePath);
                return true;
            }
            catch
            {
                return false;
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Thử xóa thư mục; nếu có file bị khóa thì tự tìm-và-đóng tiến trình khóa rồi thử lại, không cần công cụ bên thứ 3.</summary>
    private static bool TryForceDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch
        {
            // fall through to per-file unlock
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { File.Delete(file); }
                catch { TryUnlockAndDelete(file); }
            }
        }
        catch
        {
            // directory enumeration itself failed — fall through to the final delete attempt below
        }

        try
        {
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static Task<List<InstalledAppInfo>> GetInstalledAppsAsync()
    {
        return Task.Run(() =>
        {
            var results = new List<InstalledAppInfo>();
            var scans = new (RegistryHive Hive, RegistryView View)[]
            {
                (RegistryHive.LocalMachine, RegistryView.Registry64),
                (RegistryHive.LocalMachine, RegistryView.Registry32),
                (RegistryHive.CurrentUser, RegistryView.Registry64),
                (RegistryHive.CurrentUser, RegistryView.Registry32),
            };

            foreach (var (hive, view) in scans)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var uninstallKey = baseKey.OpenSubKey(UninstallKeyPath);
                    if (uninstallKey is null) continue;

                    foreach (var subName in uninstallKey.GetSubKeyNames())
                    {
                        using var sub = uninstallKey.OpenSubKey(subName);
                        if (sub is null) continue;

                        string name = sub.GetValue("DisplayName") as string ?? "";
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        if ((sub.GetValue("SystemComponent") as int?) == 1) continue;
                        if (sub.GetValue("ParentKeyName") != null) continue; // hide update entries

                        DateTime? installDate = null;
                        if (sub.GetValue("InstallDate") is string ds && ds.Length == 8 &&
                            DateTime.TryParseExact(ds, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt))
                            installDate = dt;

                        string uninstallStr = sub.GetValue("UninstallString") as string ?? "";
                        string quietStr = sub.GetValue("QuietUninstallString") as string ?? "";
                        var (appType, typeLabel) = ClassifyRegistryApp(sub, subName, uninstallStr, quietStr);

                        results.Add(new InstalledAppInfo
                        {
                            Name = name,
                            Version = sub.GetValue("DisplayVersion") as string ?? "",
                            Publisher = sub.GetValue("Publisher") as string ?? "",
                            InstallDate = installDate,
                            EstimatedSizeKb = Convert.ToInt64(sub.GetValue("EstimatedSize") ?? 0L),
                            UninstallString = uninstallStr,
                            QuietUninstallString = quietStr,
                            InstallLocation = sub.GetValue("InstallLocation") as string ?? "",
                            RegistryKeyPath = $@"{UninstallKeyPath}\{subName}",
                            Hive = hive,
                            View = view,
                            AppType = appType,
                            TypeLabel = typeLabel,
                        });
                    }
                }
                catch
                {
                    // skip inaccessible hive/view
                }
            }

            results.AddRange(ScanMsixApps());
            results.AddRange(ScanScoopApps());
            results.AddRange(ScanChocolateyApps());
            results.AddRange(ScanWinGetPortableApps(results));

            return results
                .GroupBy(a => (a.Name, a.Version, a.AppType))
                .Select(g => g.First())
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        });
    }

    private static (InstalledAppType Type, string Label) ClassifyRegistryApp(
        RegistryKey sub, string subKeyName, string uninstallStr, string quietStr)
    {
        string cmd = !string.IsNullOrWhiteSpace(uninstallStr) ? uninstallStr : quietStr;

        if ((sub.GetValue("WindowsInstaller") as int?) == 1 ||
            cmd.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
            return (InstalledAppType.Msi, "MSI");

        if (cmd.Contains("dfshim.dll", StringComparison.OrdinalIgnoreCase))
            return (InstalledAppType.ClickOnce, "ClickOnce");

        if (subKeyName.StartsWith("Steam App ", StringComparison.OrdinalIgnoreCase) ||
            cmd.StartsWith("steam://", StringComparison.OrdinalIgnoreCase))
            return (InstalledAppType.Game, "Steam");

        if (cmd.StartsWith("com.epicgames.launcher://", StringComparison.OrdinalIgnoreCase))
            return (InstalledAppType.Game, "Epic Games");

        if (cmd.StartsWith("uplay://", StringComparison.OrdinalIgnoreCase) ||
            cmd.StartsWith("battlenet://", StringComparison.OrdinalIgnoreCase) ||
            cmd.StartsWith("riotclient://", StringComparison.OrdinalIgnoreCase))
            return (InstalledAppType.Game, "Game");

        if (subKeyName.EndsWith("_is1", StringComparison.OrdinalIgnoreCase) ||
            cmd.Contains("unins000.exe", StringComparison.OrdinalIgnoreCase))
            return (InstalledAppType.Win32, "Win32 (Inno)");

        if (cmd.Contains("Update.exe", StringComparison.OrdinalIgnoreCase) &&
            cmd.Contains("--uninstall", StringComparison.OrdinalIgnoreCase))
            return (InstalledAppType.Win32, "Win32 (Squirrel)");

        if (sub.GetValue("NSIS:Language") != null)
            return (InstalledAppType.Win32, "Win32 (NSIS)");

        if (sub.GetValue("BundleProviderKey") != null)
            return (InstalledAppType.Win32, "Win32 (WiX)");

        return (InstalledAppType.Win32, "Win32");
    }

    private static string ResolveMsixResource(string packageFullName, string packageName, string rawValue, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawValue)) return fallback;
        if (!rawValue.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return rawValue;

        string[] candidates = rawValue.Contains("//", StringComparison.Ordinal)
            ? new[] { $"@{{{packageFullName}?{rawValue}}}" }
            : new[]
            {
                $"@{{{packageFullName}?{rawValue}}}",
                $"@{{{packageFullName}?ms-resource://{packageName}/Resources/{rawValue["ms-resource:".Length..].TrimStart('/')}}}",
                $"@{{{packageFullName}?ms-resource://{packageName}/{rawValue["ms-resource:".Length..].TrimStart('/')}}}",
            };

        var sb = new StringBuilder(512);
        foreach (var src in candidates)
        {
            sb.Clear();
            if (SHLoadIndirectString(src, sb, (uint)sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0)
                return sb.ToString();
        }
        return fallback;
    }

    private static string ExtractCnFromPublisher(string publisher)
    {
        if (string.IsNullOrWhiteSpace(publisher)) return "";
        int idx = publisher.IndexOf("CN=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return publisher;
        string rest = publisher[(idx + 3)..];
        int comma = rest.IndexOf(',');
        return (comma >= 0 ? rest[..comma] : rest).Trim();
    }

    private static List<InstalledAppInfo> ScanMsixApps()
    {
        var list = new List<InstalledAppInfo>();
        try
        {
            const string script =
                "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
                "Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage -and -not $_.NonRemovable } | ForEach-Object { " +
                "$dn = ''; $pdn = ''; " +
                "if ($_.InstallLocation) { " +
                "$mp = Join-Path $_.InstallLocation 'AppxManifest.xml'; " +
                "if (Test-Path -LiteralPath $mp) { try { [xml]$x = Get-Content -LiteralPath $mp -Raw -ErrorAction SilentlyContinue; $dn = [string]$x.Package.Properties.DisplayName; $pdn = [string]$x.Package.Properties.PublisherDisplayName } catch {} } " +
                "}; " +
                "[PSCustomObject]@{ Name = $_.Name; PackageFullName = $_.PackageFullName; PackageFamilyName = $_.PackageFamilyName; Version = [string]$_.Version; Publisher = $_.Publisher; InstallLocation = $_.InstallLocation; SignatureKind = [string]$_.SignatureKind; DisplayName = $dn; PublisherDisplayName = $pdn } " +
                "} | ConvertTo-Json -Compress";

            var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{script}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };

            using var proc = Process.Start(psi);
            if (proc is null) return list;
            string json = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(15000);
            if (string.IsNullOrWhiteSpace(json)) return list;

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                    TryAddMsixElement(el, list);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                TryAddMsixElement(doc.RootElement, list);
            }
        }
        catch
        {
            // PowerShell or Appx unavailable
        }
        return list;
    }

    private static void TryAddMsixElement(JsonElement el, List<InstalledAppInfo> list)
    {
        string pkgName = el.TryGetProperty("Name", out var pName) ? pName.GetString() ?? "" : "";
        string fullName = el.TryGetProperty("PackageFullName", out var pFull) ? pFull.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(fullName)) return;

        string familyName = el.TryGetProperty("PackageFamilyName", out var pFam) ? pFam.GetString() ?? "" : "";
        string version = el.TryGetProperty("Version", out var pVer) ? pVer.GetString() ?? "" : "";
        string publisherRaw = el.TryGetProperty("Publisher", out var pPub) ? pPub.GetString() ?? "" : "";
        string installLoc = el.TryGetProperty("InstallLocation", out var pLoc) ? pLoc.GetString() ?? "" : "";
        string sigKind = el.TryGetProperty("SignatureKind", out var pSig) ? pSig.GetString() ?? "" : "";
        string rawDisplay = el.TryGetProperty("DisplayName", out var pDisp) ? pDisp.GetString() ?? "" : "";
        string rawPubDisp = el.TryGetProperty("PublisherDisplayName", out var pPubDisp) ? pPubDisp.GetString() ?? "" : "";

        string displayName = ResolveMsixResource(fullName, pkgName, rawDisplay, pkgName);
        string publisher = ResolveMsixResource(fullName, pkgName, rawPubDisp, ExtractCnFromPublisher(publisherRaw));
        string typeLabel = sigKind switch
        {
            "Store" => "MSIX (Store)",
            "Developer" => "MSIX (Sideload)",
            _ => "MSIX",
        };

        DateTime? installDate = null;
        if (!string.IsNullOrWhiteSpace(installLoc) && Directory.Exists(installLoc))
        {
            try { installDate = Directory.GetCreationTime(installLoc); } catch { }
        }

        list.Add(new InstalledAppInfo
        {
            Name = displayName,
            Version = version,
            Publisher = publisher,
            InstallDate = installDate,
            InstallLocation = installLoc,
            UninstallString = $"Remove-AppxPackage -Package \"{fullName}\"",
            AppType = InstalledAppType.Msix,
            TypeLabel = typeLabel,
            PackageFullName = fullName,
            PackageFamilyName = familyName,
        });
    }

    private static List<InstalledAppInfo> ScanScoopApps()
    {
        var list = new List<InstalledAppInfo>();
        string scoopRoot = Environment.GetEnvironmentVariable("SCOOP")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop");
        string appsDir = Path.Combine(scoopRoot, "apps");
        if (!Directory.Exists(appsDir)) return list;

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(appsDir))
            {
                string appName = Path.GetFileName(dir);
                if (string.Equals(appName, "scoop", StringComparison.OrdinalIgnoreCase)) continue;

                string manifest = Path.Combine(dir, "current", "manifest.json");
                string version = "";
                string publisher = "Scoop";
                if (File.Exists(manifest))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
                        if (doc.RootElement.TryGetProperty("version", out var v))
                            version = v.GetString() ?? "";
                        if (doc.RootElement.TryGetProperty("homepage", out var h))
                        {
                            if (Uri.TryCreate(h.GetString(), UriKind.Absolute, out var uri))
                                publisher = uri.Host;
                        }
                    }
                    catch { }
                }

                DateTime? installDate = null;
                try { installDate = Directory.GetCreationTime(dir); } catch { }

                list.Add(new InstalledAppInfo
                {
                    Name = appName,
                    Version = version,
                    Publisher = publisher,
                    InstallDate = installDate,
                    InstallLocation = dir,
                    UninstallString = $"scoop uninstall {appName}",
                    AppType = InstalledAppType.Scoop,
                    TypeLabel = "Scoop",
                });
            }
        }
        catch { }
        return list;
    }

    private static List<InstalledAppInfo> ScanChocolateyApps()
    {
        var list = new List<InstalledAppInfo>();
        string chocoRoot = Environment.GetEnvironmentVariable("ChocolateyInstall")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "chocolatey");
        string libDir = Path.Combine(chocoRoot, "lib");
        if (!Directory.Exists(libDir)) return list;

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(libDir))
            {
                string pkgName = Path.GetFileName(dir);
                string title = pkgName;
                string version = "";
                string publisher = "Chocolatey";

                var nuspec = Directory.EnumerateFiles(dir, "*.nuspec").FirstOrDefault();
                if (nuspec != null)
                {
                    try
                    {
                        var xdoc = System.Xml.Linq.XDocument.Load(nuspec);
                        var meta = xdoc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "metadata");
                        if (meta != null)
                        {
                            string? t = meta.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value;
                            string? v = meta.Elements().FirstOrDefault(e => e.Name.LocalName == "version")?.Value;
                            string? a = meta.Elements().FirstOrDefault(e => e.Name.LocalName == "authors")?.Value;
                            if (!string.IsNullOrWhiteSpace(t)) title = t;
                            if (!string.IsNullOrWhiteSpace(v)) version = v;
                            if (!string.IsNullOrWhiteSpace(a)) publisher = a;
                        }
                    }
                    catch { }
                }

                DateTime? installDate = null;
                try { installDate = Directory.GetCreationTime(dir); } catch { }

                list.Add(new InstalledAppInfo
                {
                    Name = title,
                    Version = version,
                    Publisher = publisher,
                    InstallDate = installDate,
                    InstallLocation = dir,
                    UninstallString = $"choco uninstall {pkgName} -y",
                    AppType = InstalledAppType.Chocolatey,
                    TypeLabel = "Chocolatey",
                });
            }
        }
        catch { }
        return list;
    }

    private static List<InstalledAppInfo> ScanWinGetPortableApps(List<InstalledAppInfo> existing)
    {
        var list = new List<InstalledAppInfo>();
        string pkgRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
        if (!Directory.Exists(pkgRoot)) return list;

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(pkgRoot))
            {
                if (existing.Any(a => !string.IsNullOrWhiteSpace(a.InstallLocation) &&
                    string.Equals(a.InstallLocation.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                    continue;

                string folderName = Path.GetFileName(dir);
                int srcIdx = folderName.IndexOf("_Microsoft.Winget.Source_", StringComparison.OrdinalIgnoreCase);
                string pkgId = srcIdx > 0 ? folderName[..srcIdx] : folderName;
                string displayName = pkgId.Contains('.') ? pkgId[(pkgId.IndexOf('.') + 1)..] : pkgId;
                string publisher = pkgId.Contains('.') ? pkgId[..pkgId.IndexOf('.')] : "WinGet";

                DateTime? installDate = null;
                try { installDate = Directory.GetCreationTime(dir); } catch { }

                list.Add(new InstalledAppInfo
                {
                    Name = displayName,
                    Publisher = publisher,
                    InstallDate = installDate,
                    InstallLocation = dir,
                    UninstallString = $"winget uninstall --id \"{pkgId}\" --exact",
                    AppType = InstalledAppType.WinGet,
                    TypeLabel = "WinGet",
                });
            }
        }
        catch { }
        return list;
    }

    public static bool LaunchUninstaller(InstalledAppInfo app)
    {
        string cmd = !string.IsNullOrWhiteSpace(app.UninstallString) ? app.UninstallString : app.QuietUninstallString;
        if (string.IsNullOrWhiteSpace(cmd)) return false;

        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c {cmd}") { UseShellExecute = true };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> LaunchUninstallerAndWaitAsync(InstalledAppInfo app)
    {
        if (app.AppType == InstalledAppType.Msix && !string.IsNullOrWhiteSpace(app.PackageFullName))
        {
            await Task.Run(() => TerminateAppProcessesAndServices(app));
            return await RunPowerShellUninstallAsync(app.PackageFullName, allUsers: false);
        }

        string cmd = !string.IsNullOrWhiteSpace(app.UninstallString) ? app.UninstallString : app.QuietUninstallString;
        if (string.IsNullOrWhiteSpace(cmd)) return false;

        await Task.Run(() => TerminateAppProcessesAndServices(app));

        // Protocol URIs (e.g. steam://uninstall/730, com.epicgames.launcher://...) require ShellExecute
        if (Uri.TryCreate(cmd.Trim(), UriKind.Absolute, out var uri) &&
            !string.Equals(uri.Scheme, "file", StringComparison.OrdinalIgnoreCase) &&
            cmd.Contains("://", StringComparison.Ordinal))
        {
            try
            {
                Process.Start(new ProcessStartInfo(cmd.Trim()) { UseShellExecute = true });
                return true;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c {cmd}")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            await proc.WaitForExitAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> RunPowerShellUninstallAsync(string packageFullName, bool allUsers)
    {
        try
        {
            string escaped = packageFullName.Replace("'", "''");
            string flag = allUsers ? " -AllUsers" : "";
            var psi = new ProcessStartInfo(
                "powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"Remove-AppxPackage{flag} -Package '{escaped}'\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            await proc.WaitForExitAsync();
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool ForceRemove(InstalledAppInfo app, bool deleteInstallFolder)
    {
        TerminateAppProcessesAndServices(app);

        if (app.AppType == InstalledAppType.Msix && !string.IsNullOrWhiteSpace(app.PackageFullName))
        {
            bool removed = RunPowerShellUninstallAsync(app.PackageFullName, allUsers: false).GetAwaiter().GetResult();
            if (!removed)
                removed = RunPowerShellUninstallAsync(app.PackageFullName, allUsers: true).GetAwaiter().GetResult();

            if (deleteInstallFolder && !string.IsNullOrWhiteSpace(app.PackageFamilyName))
            {
                string pkgData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Packages",
                    app.PackageFamilyName);
                if (Directory.Exists(pkgData))
                    TryForceDeleteDirectory(pkgData);
            }
            return removed;
        }

        bool ok = true;
        if (!string.IsNullOrWhiteSpace(app.RegistryKeyPath))
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(app.Hive, app.View);
                baseKey.DeleteSubKeyTree(app.RegistryKeyPath, throwOnMissingSubKey: false);
            }
            catch
            {
                ok = false;
            }
        }

        if (deleteInstallFolder && !string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation))
        {
            if (!TryDeleteDirectoryWithRetry(app.InstallLocation))
                ok = false;
            else
                RemoveEmptyParentFolders(app.InstallLocation);
        }

        return ok;
    }

    private static bool TryDeleteDirectoryWithRetry(string path)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                // Clear ReadOnly attributes that can block deletion
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        var attr = File.GetAttributes(file);
                        if ((attr & FileAttributes.ReadOnly) != 0)
                            File.SetAttributes(file, attr & ~FileAttributes.ReadOnly);
                    }
                    catch { }
                }
                Directory.Delete(path, recursive: true);
                return true;
            }
            catch
            {
                if (attempt < 2) System.Threading.Thread.Sleep(350);
            }
        }
        return !Directory.Exists(path);
    }

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static string? TryGetProcessExePath(int pid)
    {
        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return QueryFullProcessImageName(hProc, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    private static string? ResolveAppFolder(InstalledAppInfo app)
    {
        string? candidate = null;
        if (!string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation))
        {
            candidate = Path.GetFullPath(app.InstallLocation).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        else
        {
            string rawCmd = !string.IsNullOrWhiteSpace(app.UninstallString) ? app.UninstallString : app.QuietUninstallString;
            string? exe = ExtractExePathFromCommand(rawCmd);
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                candidate = Path.GetDirectoryName(exe)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        if (string.IsNullOrWhiteSpace(candidate)) return null;

        // Never treat system or top-level root folders as the app's own folder
        string[] protectedRoots =
        {
            Path.GetPathRoot(candidate) ?? "",
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetEnvironmentVariable("ProgramW6432") ?? "",
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        };
        if (protectedRoots.Any(r => !string.IsNullOrEmpty(r) &&
            string.Equals(r.TrimEnd(Path.DirectorySeparatorChar), candidate, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        return candidate;
    }

    private static string? ExtractExePathFromCommand(string cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return null;
        cmd = cmd.Trim();
        if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            if (end > 1) return cmd[1..end];
        }
        int exeIdx = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0) return cmd[..(exeIdx + 4)].Trim();
        return null;
    }

    public static void TerminateAppProcessesAndServices(InstalledAppInfo app)
    {
        string? appFolder = ResolveAppFolder(app);
        if (string.IsNullOrWhiteSpace(appFolder)) return;

        string folderPrefix = appFolder + Path.DirectorySeparatorChar;
        string? uninstallerExe = ExtractExePathFromCommand(!string.IsNullOrWhiteSpace(app.QuietUninstallString) ? app.QuietUninstallString : app.UninstallString);

        // 1. Stop any Windows services whose binary resides inside the app's install folder
        try
        {
            using var servicesKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (servicesKey != null)
            {
                foreach (var svcName in servicesKey.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = servicesKey.OpenSubKey(svcName);
                        string? imagePath = sub?.GetValue("ImagePath")?.ToString();
                        if (string.IsNullOrWhiteSpace(imagePath)) continue;
                        string expanded = Environment.ExpandEnvironmentVariables(imagePath);
                        string? svcExe = ExtractExePathFromCommand(expanded);
                        if (string.IsNullOrEmpty(svcExe) || !svcExe.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
                            continue;

                        using var sc = new ServiceController(svcName);
                        if (sc.Status != ServiceControllerStatus.Stopped && sc.Status != ServiceControllerStatus.StopPending)
                        {
                            sc.Stop();
                            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        // 2. Kill all running processes (both 32-bit & 64-bit) whose exe resides inside the app's folder
        int currentPid = Environment.ProcessId;
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == currentPid || proc.Id <= 4) continue;
                string? exePath = TryGetProcessExePath(proc.Id);
                if (string.IsNullOrEmpty(exePath)) continue;
                if (!exePath.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(uninstallerExe) &&
                    string.Equals(exePath, uninstallerExe, StringComparison.OrdinalIgnoreCase))
                    continue;

                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }
    }

    /// <summary>Sau khi xóa thư mục cài đặt, dọn luôn các thư mục cha (vd thư mục theo tên nhà phát hành như
    /// "Program Files\VS Revo Group") nếu chúng rỗng - nhưng không bao giờ đụng tới Program Files/ProgramData gốc.</summary>
    private static void RemoveEmptyParentFolders(string deletedPath)
    {
        var protectedRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetEnvironmentVariable("ProgramW6432") ?? "",
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };

        string normalized = deletedPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? parent = Path.GetDirectoryName(normalized);
        while (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
        {
            if (protectedRoots.Any(r => string.Equals(r, parent, StringComparison.OrdinalIgnoreCase)))
                break;

            try
            {
                if (Directory.EnumerateFileSystemEntries(parent).Any())
                    break;
                Directory.Delete(parent);
            }
            catch
            {
                break;
            }

            parent = Path.GetDirectoryName(parent);
        }
    }

    private static string StripVersionSuffix(string appName)
    {
        string cleaned = appName.Trim();
        // Strip trailing arch/bitness tags like "(x86)", "(x64)", "(64-bit)", "(32-bit)"
        cleaned = System.Text.RegularExpressions.Regex.Replace(
            cleaned, @"\s*\((?:x86|x64|32-bit|64-bit)\)\s*$", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        // Strip trailing version numbers like " 6.51", " v1.4.1.1026", " 24.08"
        cleaned = System.Text.RegularExpressions.Regex.Replace(
            cleaned, @"\s+v?\d+(?:\.\d+)+.*$", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        return cleaned;
    }

    private static bool MatchesAppName(string candidateName, string appName, string baseName)
    {
        if (candidateName.Contains(appName, StringComparison.OrdinalIgnoreCase))
            return true;
        if (baseName.Length >= 4 && candidateName.Contains(baseName, StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    public static Task<List<LeftoverItem>> ScanLeftoversAsync(string appName, InstalledAppInfo? app = null)
    {
        return Task.Run(() =>
        {
            var items = new List<LeftoverItem>();
            if (string.IsNullOrWhiteSpace(appName) || appName.Length < 3) return items;
            string baseName = StripVersionSuffix(appName);

            if (app?.AppType == InstalledAppType.Msix && !string.IsNullOrWhiteSpace(app.PackageFamilyName))
            {
                string pkgData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Packages",
                    app.PackageFamilyName);
                if (Directory.Exists(pkgData))
                    items.Add(new LeftoverItem { Path = pkgData });
            }

            // Leftover folders in common install/data roots (machine-wide)
            var roots = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            };
            string? progW6432 = Environment.GetEnvironmentVariable("ProgramW6432");
            if (!string.IsNullOrWhiteSpace(progW6432) &&
                !roots.Any(r => string.Equals(r, progW6432, StringComparison.OrdinalIgnoreCase)))
            {
                roots.Add(progW6432);
            }

            // Quét cho tất cả user (giống Revo "All Users"), không chỉ user hiện tại
            string usersRoot = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? @"C:\Users";
            try
            {
                foreach (var userDir in Directory.EnumerateDirectories(usersRoot))
                {
                    roots.Add(Path.Combine(userDir, "AppData", "Local"));
                    roots.Add(Path.Combine(userDir, "AppData", "Roaming"));
                }
            }
            catch
            {
                // fall back to current user only if we can't enumerate other profiles
                roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            }

            foreach (var root in roots.Distinct())
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                try
                {
                    foreach (var dir in Directory.EnumerateDirectories(root))
                    {
                        var dirName = Path.GetFileName(dir);
                        if (MatchesAppName(dirName, appName, baseName))
                            items.Add(new LeftoverItem { Path = dir });
                    }
                }
                catch
                {
                    // skip inaccessible root
                }
            }

            // Shortcut (.lnk) rác ở Start Menu / Desktop - quét thêm 1 cấp con vì shortcut thường nằm
            // trong thư mục con theo tên nhà phát hành (vd Start Menu\Programs\VS Revo Group\Revo Uninstaller Pro.lnk).
            string commonStartMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
            string userStartMenu = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
            var shortcutRoots = new List<string>
            {
                string.IsNullOrWhiteSpace(commonStartMenu) ? "" : Path.Combine(commonStartMenu, "Programs"),
                string.IsNullOrWhiteSpace(userStartMenu) ? "" : Path.Combine(userStartMenu, "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            };

            var matchedShortcutDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void ScanShortcutFolder(string folder)
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
                try
                {
                    foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
                    {
                        bool isDir = Directory.Exists(entry);
                        bool isLnk = !isDir && entry.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
                        if (!isDir && !isLnk) continue;
                        var name = isDir ? Path.GetFileName(entry) : Path.GetFileNameWithoutExtension(entry);
                        if (MatchesAppName(name, appName, baseName))
                        {
                            items.Add(new LeftoverItem { Path = entry, IsFile = isLnk });
                            if (isDir) matchedShortcutDirs.Add(entry);
                        }
                    }
                }
                catch
                {
                    // skip inaccessible folder
                }
            }

            foreach (var shortcutRoot in shortcutRoots.Distinct())
            {
                ScanShortcutFolder(shortcutRoot);
                if (!Directory.Exists(shortcutRoot)) continue;
                try
                {
                    foreach (var subDir in Directory.EnumerateDirectories(shortcutRoot))
                    {
                        if (!matchedShortcutDirs.Contains(subDir))
                            ScanShortcutFolder(subDir);
                    }
                }
                catch
                {
                    // skip inaccessible folder
                }
            }

            // Leftover registry subkeys under HKCU/HKLM Software and Uninstall keys
            var regRoots = new (RegistryHive Hive, RegistryView View, string Path, bool CheckDisplayName)[]
            {
                (RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE", false),
                (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE", false),
                (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE", false),
                (RegistryHive.CurrentUser, RegistryView.Registry64, UninstallKeyPath, true),
                (RegistryHive.LocalMachine, RegistryView.Registry64, UninstallKeyPath, true),
                (RegistryHive.LocalMachine, RegistryView.Registry32, UninstallKeyPath, true),
            };

            foreach (var (hive, view, path, checkDisplayName) in regRoots)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var softwareKey = baseKey.OpenSubKey(path);
                    if (softwareKey is null) continue;

                    foreach (var subName in softwareKey.GetSubKeyNames())
                    {
                        bool matched = MatchesAppName(subName, appName, baseName);
                        if (!matched && checkDisplayName)
                        {
                            try
                            {
                                using var subKey = softwareKey.OpenSubKey(subName);
                                string? displayName = subKey?.GetValue("DisplayName")?.ToString();
                                if (!string.IsNullOrWhiteSpace(displayName))
                                    matched = MatchesAppName(displayName, appName, baseName);
                            }
                            catch { }
                        }

                        if (matched)
                            items.Add(new LeftoverItem { Path = $@"{path}\{subName}", IsRegistry = true, Hive = hive, View = view });
                    }
                }
                catch
                {
                    // skip inaccessible hive/view
                }
            }

            return items;
        });
    }

    public static (int Deleted, int Scheduled, int Failed) DeleteLeftovers(IEnumerable<LeftoverItem> items)
    {
        int deleted = 0, scheduled = 0, failed = 0;
        foreach (var item in items)
        {
            if (item.IsRegistry)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(item.Hive, item.View);
                    baseKey.DeleteSubKeyTree(item.Path, throwOnMissingSubKey: false);
                    deleted++;
                }
                catch
                {
                    failed++;
                }
                continue;
            }

            if (item.IsFile)
            {
                try
                {
                    if (File.Exists(item.Path)) File.Delete(item.Path);
                    deleted++;
                }
                catch
                {
                    failed++;
                }
                continue;
            }

            if (!Directory.Exists(item.Path))
            {
                deleted++;
                continue;
            }

            // Bước 1: thử xóa trực tiếp, hoặc tự tìm và đóng tiến trình đang khóa file rồi xóa lại (built-in, không cần công cụ bên thứ 3).
            if (TryForceDeleteDirectory(item.Path))
            {
                deleted++;
                continue;
            }

            // Bước 2: nếu vẫn không xóa được (driver/antivirus khóa ở mức thấp, không có handle để đóng),
            // đặt lịch xóa khi khởi động lại máy (MOVEFILE_DELAY_UNTIL_REBOOT).
            if (ScheduleDirectoryDeleteOnReboot(item.Path))
                scheduled++;
            else
                failed++;
        }
        return (deleted, scheduled, failed);
    }

    /// <summary>Đánh dấu toàn bộ file/thư mục con để Windows tự xóa khi khởi động lại (MOVEFILE_DELAY_UNTIL_REBOOT).
    /// File cần xóa trước (bottom-up) để thư mục rỗng khi tới lượt bị xóa.</summary>
    private static bool ScheduleDirectoryDeleteOnReboot(string path)
    {
        bool anyScheduled = false;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                anyScheduled |= MoveFileEx(file, null, MOVEFILE_DELAY_UNTIL_REBOOT);

            var dirs = Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories)
                .OrderByDescending(d => d.Length); // leaf directories first
            foreach (var dir in dirs)
                anyScheduled |= MoveFileEx(dir, null, MOVEFILE_DELAY_UNTIL_REBOOT);

            anyScheduled |= MoveFileEx(path, null, MOVEFILE_DELAY_UNTIL_REBOOT);
        }
        catch
        {
            return anyScheduled;
        }
        return anyScheduled;
    }
}
