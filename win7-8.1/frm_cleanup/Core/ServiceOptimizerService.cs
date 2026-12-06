using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.ServiceProcess;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public enum ServiceRisk { Safe, Caution, Unknown }

public sealed class ServiceInfoItem
{
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public ServiceControllerStatus Status { get; set; }
    public ServiceStartMode StartMode { get; set; }
    public ServiceRisk Risk { get; init; } = ServiceRisk.Unknown;
    public string Recommendation { get; init; } = "";
    public bool IsSelected { get; set; }
}

/// <summary>
/// Danh sách service được biết là an toàn để Disable trên máy thông thường (không dùng tính năng liên quan),
/// kèm mô tả rủi ro. Danh sách này KHÔNG đụng tới service lõi hệ thống (RPC, DCOM, Winmgmt, ...).
/// </summary>
public static class ServiceOptimizerService
{
    public static readonly IReadOnlyDictionary<string, (ServiceRisk Risk, string ViRecommendation, string EnRecommendation)> Curated =
        new Dictionary<string, (ServiceRisk, string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["DiagTrack"] = (ServiceRisk.Safe, "Thu thập dữ liệu chẩn đoán gửi Microsoft. An toàn để tắt.", "Connected User Experiences and Telemetry. Safe to disable."),
            ["dmwappushservice"] = (ServiceRisk.Safe, "Dịch vụ push thông báo WAP, hiếm khi cần trên PC cá nhân.", "WAP Push Message Routing. Rarely needed on a PC."),
            ["MapsBroker"] = (ServiceRisk.Safe, "Tải trước bản đồ offline. Tắt nếu không dùng Windows Maps.", "Downloads/updates offline maps. Safe if you don't use Maps app."),
            ["RetailDemo"] = (ServiceRisk.Safe, "Chỉ dùng cho máy demo tại cửa hàng. An toàn để tắt.", "Retail Demo Service, only used on store demo units."),
            ["WerSvc"] = (ServiceRisk.Safe, "Gửi báo cáo lỗi (Windows Error Reporting) cho Microsoft.", "Windows Error Reporting Service."),
            ["Fax"] = (ServiceRisk.Safe, "Dịch vụ Fax. Tắt nếu không dùng máy Fax.", "Fax service. Safe if you don't use fax."),
            ["PhoneSvc"] = (ServiceRisk.Safe, "Hỗ trợ tính năng điện thoại (Phone Link). Tắt nếu không dùng.", "Phone Service, used for Phone Link features."),
            ["RemoteRegistry"] = (ServiceRisk.Safe, "Cho phép sửa registry từ máy khác qua mạng. Nên tắt vì lý do an ninh.", "Allows remote registry editing over network. Disable for security."),
            ["XblAuthManager"] = (ServiceRisk.Safe, "Xác thực Xbox Live. Tắt nếu không chơi game Xbox/Game Pass.", "Xbox Live auth. Safe if you don't use Xbox/Game Pass."),
            ["XblGameSave"] = (ServiceRisk.Safe, "Đồng bộ save game Xbox Live.", "Xbox Live Game Save."),
            ["XboxNetApiSvc"] = (ServiceRisk.Safe, "Hỗ trợ mạng cho Xbox app.", "Xbox Live Networking Service."),
            ["WalletService"] = (ServiceRisk.Safe, "Microsoft Wallet, ít dùng tại nhiều khu vực.", "Microsoft Wallet Service."),
            ["lfsvc"] = (ServiceRisk.Caution, "Dịch vụ định vị (Location). Tắt sẽ mất tính năng định vị trong app/Maps.", "Geolocation Service. Disabling breaks location-based apps."),
            ["SysMain"] = (ServiceRisk.Caution, "Superfetch/SysMain cải thiện tốc độ mở app trên HDD. Trên SSD có thể tắt nếu muốn giảm ghi nền; trên HDD không nên tắt.", "Superfetch. Improves app launch speed on HDD (keep on HDD; optional to disable on SSD)."),
            ["BFE"] = (ServiceRisk.Caution, "Base Filtering Engine — nền tảng của Windows Firewall và bảo mật mạng. Không nên tắt.", "Base Filtering Engine — core dependency for Windows Firewall and network security. Do not disable."),
            ["BITS"] = (ServiceRisk.Caution, "Background Intelligent Transfer Service — dùng cho Windows Update và tải nền. Không nên tắt.", "Background Intelligent Transfer Service — used by Windows Update and background downloads. Do not disable."),
            ["WSearch"] = (ServiceRisk.Caution, "Windows Search index — tắt sẽ làm tìm kiếm file/Start Menu chậm hơn.", "Windows Search indexing. Disabling slows down file/Start Menu search."),
            ["SharedAccess"] = (ServiceRisk.Caution, "Internet Connection Sharing. Tắt nếu không chia sẻ mạng.", "Internet Connection Sharing (ICS)."),
            ["TabletInputService"] = (ServiceRisk.Caution, "Hỗ trợ bàn phím cảm ứng/bút. Giữ nguyên nếu dùng laptop 2-in-1.", "Touch Keyboard and Handwriting Panel Service."),
            ["PrintNotify"] = (ServiceRisk.Caution, "Thông báo trạng thái máy in. Tắt nếu không dùng máy in thường xuyên.", "Printer notifications. Safe if printer is rarely used."),
        };

    public static Task<List<ServiceInfoItem>> GetServicesAsync()
    {
        return Task.Run(() =>
        {
            var result = new List<ServiceInfoItem>();
            foreach (var sc in ServiceController.GetServices())
            {
                try
                {
                    var risk = Curated.TryGetValue(sc.ServiceName, out var meta) ? meta.Risk : ServiceRisk.Unknown;
                    string reco = Curated.TryGetValue(sc.ServiceName, out var meta2)
                        ? Strings.T(meta2.ViRecommendation, meta2.EnRecommendation)
                        : "";

                    result.Add(new ServiceInfoItem
                    {
                        Name = sc.ServiceName,
                        DisplayName = sc.DisplayName,
                        Status = sc.Status,
                        StartMode = SafeStartType(sc),
                        Risk = risk,
                        Recommendation = reco
                    });
                }
                catch { }
                finally
                {
                    sc.Dispose();
                }
            }

            return result
                .OrderByDescending(s => s.Risk == ServiceRisk.Safe)
                .ThenByDescending(s => s.Risk == ServiceRisk.Caution)
                .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        });
    }

    private static ServiceStartMode SafeStartType(ServiceController sc)
    {
        try { return sc.StartType; }
        catch { return ServiceStartMode.Manual; }
    }

    public static Task<bool> SetStartModeAsync(string serviceName, ServiceStartMode mode)
    {
        return Task.Run(() =>
        {
            string arg = mode switch
            {
                ServiceStartMode.Disabled => "disabled",
                ServiceStartMode.Automatic => "auto",
                _ => "demand",
            };
            return RunSc($"config \"{serviceName}\" start= {arg}");
        });
    }

    public static Task<bool> StartServiceAsync(string serviceName)
    {
        return Task.Run(() =>
        {
            try
            {
                using var sc = new ServiceController(serviceName);
                if (sc.Status == ServiceControllerStatus.Running) return true;
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
                return true;
            }
            catch (Exception ex)
            {
                AppDataService.WriteLog("Services", "StartService", $"{serviceName}: {ex.Message}", LogLevel.Error);
                return false;
            }
        });
    }

    public static Task<bool> StopServiceAsync(string serviceName)
    {
        return Task.Run(() =>
        {
            try
            {
                using var sc = new ServiceController(serviceName);
                if (sc.Status == ServiceControllerStatus.Stopped) return true;
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
                return true;
            }
            catch (Exception ex)
            {
                AppDataService.WriteLog("Services", "StopService", $"{serviceName}: {ex.Message}", LogLevel.Error);
                return false;
            }
        });
    }

    private static bool RunSc(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("sc.exe", arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var proc = Process.Start(psi);
            if (proc == null)
            {
                AppDataService.WriteLog("Services", "sc.exe", $"Failed to start ({arguments})", LogLevel.Error);
                return false;
            }
            var errTask = proc.StandardError.ReadToEndAsync();
            string stdout = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(5000))
            {
                try { proc.Kill(); } catch { }
                AppDataService.WriteLog("Services", "sc.exe", $"Timeout ({arguments})", LogLevel.Error);
                return false;
            }
            string stderr = errTask.GetAwaiter().GetResult();
            if (proc.ExitCode != 0)
            {
                string msg = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                AppDataService.WriteLog("Services", "sc.exe", $"Exit {proc.ExitCode} ({arguments}): {msg.Trim()}", LogLevel.Error);
                return false;
            }
            AppDataService.WriteLog("Services", "sc.exe", $"OK ({arguments})", LogLevel.Info);
            return true;
        }
        catch (Exception ex)
        {
            AppDataService.WriteLog("Services", "sc.exe", $"{arguments}: {ex.Message}", LogLevel.Error);
            return false;
        }
    }
}
