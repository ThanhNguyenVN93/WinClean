using System.Net.NetworkInformation;

namespace frm_cleanup.Core;

public sealed class NetworkAdapterSample
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public NetworkInterfaceType Type { get; set; }
    public bool IsUp { get; set; }
    public long SpeedBps { get; set; }
    public long TotalBytesSent { get; set; }
    public long TotalBytesReceived { get; set; }
    public long DownloadBytesPerSec { get; set; }
    public long UploadBytesPerSec { get; set; }
}

/// <summary>Theo dõi băng thông mạng theo từng adapter bằng bộ đếm sẵn có của .NET
/// (NetworkInterface.GetIPv4Statistics) - không cần shell ra PowerShell/WMI vì các bộ đếm này
/// đã có sẵn, nhẹ và đủ chính xác cho mục đích hiển thị tốc độ hiện tại (giống Task Manager).</summary>
public static class NetworkMonitorService
{
    private static readonly object SampleLock = new();
    private static readonly Dictionary<string, (long Sent, long Received, DateTime At)> _lastSample = new();

    public static List<NetworkAdapterSample> Sample()
    {
        var now = DateTime.UtcNow;
        var result = new List<NetworkAdapterSample>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                continue;

            IPv4InterfaceStatistics stats;
            try { stats = nic.GetIPv4Statistics(); }
            catch { continue; }

            long sent = stats.BytesSent;
            long received = stats.BytesReceived;

            long downPerSec = 0, upPerSec = 0;
            lock (SampleLock)
            {
                if (_lastSample.TryGetValue(nic.Id, out var prev))
                {
                    double seconds = (now - prev.At).TotalSeconds;
                    if (seconds > 0.2)
                    {
                        downPerSec = (long)Math.Max(0, (received - prev.Received) / seconds);
                        upPerSec = (long)Math.Max(0, (sent - prev.Sent) / seconds);
                    }
                }
                _lastSample[nic.Id] = (sent, received, now);
            }

            result.Add(new NetworkAdapterSample
            {
                Name = nic.Name,
                Description = nic.Description,
                Type = nic.NetworkInterfaceType,
                IsUp = nic.OperationalStatus == OperationalStatus.Up,
                SpeedBps = nic.Speed,
                TotalBytesSent = sent,
                TotalBytesReceived = received,
                DownloadBytesPerSec = downPerSec,
                UploadBytesPerSec = upPerSec,
            });
        }

        return result
            .OrderByDescending(a => a.IsUp)
            .ThenByDescending(a => a.DownloadBytesPerSec + a.UploadBytesPerSec)
            .ToList();
    }

    public static string FormatSpeed(long bytesPerSec)
    {
        double bits = bytesPerSec * 8.0;
        if (bits < 1000) return $"{bits:F0} bps";
        if (bits < 1_000_000) return $"{bits / 1000.0:F1} Kbps";
        if (bits < 1_000_000_000) return $"{bits / 1_000_000.0:F2} Mbps";
        return $"{bits / 1_000_000_000.0:F2} Gbps";
    }
}
