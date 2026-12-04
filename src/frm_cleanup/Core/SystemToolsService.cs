using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class InvalidShortcutItem
{
    public string Name { get; init; } = "";
    public string ShortcutPath { get; init; } = "";
    public string TargetPath { get; init; } = "";
    public bool IsSelected { get; set; } = true;
}

public static class SystemToolsService
{
    public static Task<List<InvalidShortcutItem>> ScanInvalidShortcutsAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var results = new List<InvalidShortcutItem>();
            string[] roots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
            };

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return results;

            object? shell = Activator.CreateInstance(shellType);
            if (shell == null) return results;

            try
            {
                foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

                    foreach (var lnk in AppDataService.SafeEnumerateFiles(root, "*.lnk", ct))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            dynamic shortcut = ((dynamic)shell).CreateShortcut(lnk);
                            string target = "";
                            try
                            {
                                target = shortcut.TargetPath as string ?? "";
                            }
                            finally
                            {
                                if (Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
                            }

                            if (string.IsNullOrWhiteSpace(target)) continue;
                            string expanded = Environment.ExpandEnvironmentVariables(target.Trim());
                            if (!Path.IsPathFullyQualified(expanded)) continue;

                            if (!File.Exists(expanded) && !Directory.Exists(expanded))
                            {
                                results.Add(new InvalidShortcutItem
                                {
                                    Name = Path.GetFileNameWithoutExtension(lnk),
                                    ShortcutPath = lnk,
                                    TargetPath = expanded
                                });
                            }
                        }
                        catch { }
                    }
                }
            }
            finally
            {
                if (Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
            }

            return results;
        }, ct);
    }

    public static Task<(int Deleted, int Failed)> DeleteShortcutsAsync(IEnumerable<InvalidShortcutItem> items)
    {
        var list = items.Where(i => i.IsSelected).ToList();
        return Task.Run(() =>
        {
            int deleted = 0;
            int failed = 0;
            foreach (var item in list)
            {
                try
                {
                    if (File.Exists(item.ShortcutPath))
                    {
                        File.Delete(item.ShortcutPath);
                        deleted++;
                    }
                }
                catch
                {
                    failed++;
                }
            }
            return (deleted, failed);
        });
    }

    public static Task<(bool Success, string Output)> FlushDnsAsync()
    {
        return Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo("ipconfig.exe", "/flushdns")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) return (false, "Cannot start ipconfig.exe");
                var errTask = proc.StandardError.ReadToEndAsync();
                string output = proc.StandardOutput.ReadToEnd();
                if (!proc.WaitForExit(5000))
                {
                    try { proc.Kill(); } catch { }
                    return (false, "ipconfig.exe timed out");
                }
                _ = errTask.GetAwaiter().GetResult();
                return (proc.ExitCode == 0, output.Trim());
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        });
    }

    private static (bool Success, string Output) RunNetsh(params string[] arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("netsh.exe")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var a in arguments) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi);
            if (proc == null) return (false, "Cannot start netsh.exe");
            var errTask = proc.StandardError.ReadToEndAsync();
            string stdout = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(10000))
            {
                try { proc.Kill(); } catch { }
                return (false, "netsh.exe timed out");
            }
            string output = stdout + errTask.GetAwaiter().GetResult();
            return (proc.ExitCode == 0, output.Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static string? GetActiveAdapterName() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
            .OrderByDescending(n => n.Speed)
            .Select(n => n.Name)
            .FirstOrDefault();

    public static Task<(bool Success, string Output)> ResetWinsockAsync() =>
        Task.Run(() => RunNetsh("winsock", "reset"));

    public static Task<(bool Success, string Output)> ResetTcpIpAsync() =>
        Task.Run(() => RunNetsh("int", "ip", "reset"));

    public static Task<(bool Success, string Output)> SetDnsAsync(string primary, string secondary)
    {
        return Task.Run(() =>
        {
            if (!System.Net.IPAddress.TryParse(primary, out _) || !System.Net.IPAddress.TryParse(secondary, out _))
                return (false, "Invalid DNS IP address.");

            string? adapter = GetActiveAdapterName();
            if (adapter is null) return (false, "No active network adapter found.");

            var (ok1, out1) = RunNetsh("interface", "ip", "set", "dns", $"name={adapter}", "static", primary, "primary");
            if (!ok1) return (false, out1);

            var (ok2, out2) = RunNetsh("interface", "ip", "add", "dns", $"name={adapter}", secondary, "index=2");
            return (ok2, ok2 ? "" : out2);
        });
    }

    public static Task<(bool Success, string Output)> ResetDnsToDhcpAsync()
    {
        return Task.Run(() =>
        {
            string? adapter = GetActiveAdapterName();
            if (adapter is null) return (false, "No active network adapter found.");
            return RunNetsh("interface", "ip", "set", "dns", $"name={adapter}", "dhcp");
        });
    }
}
