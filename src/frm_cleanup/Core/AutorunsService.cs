using frm_cleanup.UI;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.ServiceProcess;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public enum AutorunCategory { RunKey, StartupFolder, Service, ScheduledTask, ShellExtension }

public sealed class AutorunEntry
{
    public AutorunCategory Category { get; init; }
    public string CategoryLabel { get; init; } = "";
    public string Name { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string Location { get; init; } = "";
    public bool IsEnabled { get; init; }
    public bool? IsSigned { get; init; }
    public object? Source { get; init; }
}

/// <summary>
/// Gộp mọi nơi phần mềm có thể tự khởi động/can thiệp vào 1 bảng duy nhất, giống Sysinternals Autoruns:
/// Run keys, Startup folder, Service tự động (không của Microsoft), Scheduled Task đang bật, Shell extension bên thứ 3.
/// Mỗi mục kèm trạng thái chữ ký số (có ký/không ký) để dễ phát hiện phần mềm lạ.
/// </summary>
public static class AutorunsService
{
    public static Task<List<AutorunEntry>> GetAllAsync() => Task.Run(() =>
    {
        var result = new List<AutorunEntry>();

        foreach (var s in StartupManagerService.GetStartupEntries())
        {
            string exePath = ExtractExePath(s.Command);
            var (signed, signPublisher) = GetSignatureInfo(exePath);
            result.Add(new AutorunEntry
            {
                Category = s.IsFolderItem ? AutorunCategory.StartupFolder : AutorunCategory.RunKey,
                CategoryLabel = s.IsFolderItem
                    ? Strings.T("Thư mục khởi động", "Startup Folder")
                    : Strings.T("Khóa Registry Run", "Registry Run Key"),
                Name = s.Name,
                Publisher = string.IsNullOrWhiteSpace(signPublisher) ? s.Publisher : signPublisher,
                Location = s.Location,
                IsEnabled = s.IsEnabled,
                IsSigned = signed,
                Source = s,
            });
        }

        foreach (var svc in GetThirdPartyAutoServices())
            result.Add(svc);

        try
        {
            var tasks = ScheduledTaskService.GetTasksAsync().GetAwaiter().GetResult();
            foreach (var t in tasks.Where(t => t.Enabled))
            {
                result.Add(new AutorunEntry
                {
                    Category = AutorunCategory.ScheduledTask,
                    CategoryLabel = Strings.T("Lịch tác vụ", "Scheduled Task"),
                    Name = t.Name,
                    Publisher = t.Author,
                    Location = t.Path,
                    IsEnabled = t.Enabled,
                    IsSigned = null,
                    Source = t,
                });
            }
        }
        catch { /* schtasks unavailable */ }

        try
        {
            foreach (var entry in ContextMenuCleanerService.Scan().Where(e => !e.IsSystem))
            {
                var (signed, signPublisher) = GetSignatureInfo(ExtractExePath(entry.Target));
                result.Add(new AutorunEntry
                {
                    Category = AutorunCategory.ShellExtension,
                    CategoryLabel = Strings.T("Tiện ích Menu chuột phải", "Shell Extension"),
                    Name = entry.Name,
                    Publisher = signPublisher,
                    Location = entry.Target,
                    IsEnabled = true,
                    IsSigned = signed,
                    Source = entry,
                });
            }
        }
        catch { /* ignore */ }

        return result;
    });

    private static List<AutorunEntry> GetThirdPartyAutoServices()
    {
        var result = new List<AutorunEntry>();
        try
        {
            using var servicesKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (servicesKey is null) return result;

            foreach (var controller in ServiceController.GetServices())
            {
                if (controller.StartType != ServiceStartMode.Automatic)
                {
                    controller.Dispose();
                    continue;
                }

                string imagePath = "";
                try
                {
                    using var svcKey = servicesKey.OpenSubKey(controller.ServiceName);
                    imagePath = svcKey?.GetValue("ImagePath") as string ?? "";
                }
                catch { }

                string exePath = ExtractExePath(imagePath);
                var (signed, signPublisher) = GetSignatureInfo(exePath);

                // Chỉ liệt kê service không ký Microsoft — tab Tối ưu Dịch vụ đã quản lý toàn bộ service rồi,
                // ở đây chỉ tập trung "phần mềm lạ" tự khởi động cùng Windows.
                bool looksMicrosoft = signPublisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
                if (signed == true && looksMicrosoft)
                {
                    controller.Dispose();
                    continue;
                }

                result.Add(new AutorunEntry
                {
                    Category = AutorunCategory.Service,
                    CategoryLabel = Strings.T("Dịch vụ tự động", "Automatic Service"),
                    Name = controller.DisplayName,
                    Publisher = signPublisher,
                    Location = exePath,
                    IsEnabled = true,
                    IsSigned = signed,
                    Source = controller,
                });
            }
        }
        catch { /* ignore */ }
        return result;
    }

    private static string ExtractExePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return "";
        command = command.Trim().Replace("\\??\\", "");
        if (command.StartsWith("\""))
        {
            int end = command.IndexOf('"', 1);
            if (end > 1) return command[1..end];
        }
        int exeIdx = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0) return command[..(exeIdx + 4)].Trim('"');
        return command.Trim('"');
    }

    private static (bool? Signed, string Publisher) GetSignatureInfo(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return (null, "");
        try
        {
            using var cert = X509Certificate.CreateFromSignedFile(exePath);
            string subject = cert.Subject;
            int cnIndex = subject.IndexOf("CN=", StringComparison.OrdinalIgnoreCase);
            string publisher = cnIndex >= 0
                ? subject[(cnIndex + 3)..].Split(',')[0].Trim()
                : subject;
            return (true, publisher);
        }
        catch
        {
            return (false, "");
        }
    }
}
