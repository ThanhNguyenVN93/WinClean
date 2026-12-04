using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using frm_cleanup.UI;

namespace frm_cleanup.Core;

public enum DiskHealthStatus { Healthy, Warning, Unhealthy, Unknown }

public sealed class DiskHealthItem
{
    public uint Index { get; set; }
    public string FriendlyName { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public string MediaType { get; set; } = ""; // SSD / HDD / Unspecified
    public string BusType { get; set; } = ""; // SATA / NVMe / USB / ...
    public long SizeBytes { get; set; }
    public DiskHealthStatus Status { get; set; } = DiskHealthStatus.Unknown;

    public int? TemperatureC { get; set; }
    public byte? WearPercentUsed { get; set; } // 0-100, chỉ có với SSD hỗ trợ
    public ulong? PowerOnHours { get; set; }
    public ulong? ReadErrorsUncorrected { get; set; }
    public ulong? WriteErrorsUncorrected { get; set; }
    public bool ReliabilityCounterAvailable { get; set; }
    public string Source { get; set; } = ""; // "WMI" hoặc "NVMe Passthrough (nâng cao)"

    public string DevicePath => $@"\\.\PhysicalDrive{Index}";
}

/// <summary>Đọc tình trạng sức khỏe ổ đĩa. Bản chuẩn dùng WMI MSFT_PhysicalDisk + MSFT_StorageReliabilityCounter
/// (namespace root\Microsoft\Windows\Storage - chính API nền của Windows Storage Spaces/"Tối ưu ổ đĩa",
/// không phải lệnh ATA/NVMe thô nên hoạt động với hầu hết cấu hình). Một số ổ NVMe nằm sau Intel VMD/RST
/// (driver iaStorA.sys) sẽ không trả dữ liệu qua đường này. Tùy chọn nâng cao đọc thêm bằng NVMe Health
/// Information Log Page (IOCTL_STORAGE_QUERY_PROPERTY chuẩn của Windows, không phải IOCTL riêng của Intel)
/// - vẫn có thể thất bại nếu ổ bị Intel VMD ẩn hoàn toàn khỏi tầng NVMe chuẩn, lúc đó cần IOCTL riêng của
/// Intel RST (chưa triển khai - rủi ro cao vì không có tài liệu chính thức, dễ vỡ giữa các bản driver).</summary>
public static class DiskHealthService
{
    public static Task<List<DiskHealthItem>> GetDisksAsync(bool useAdvancedFallback) => Task.Run(() =>
    {
        var items = new List<DiskHealthItem>();

        try
        {
            var scope = new ManagementScope(@"root\Microsoft\Windows\Storage");
            scope.Connect();

            using var searcher = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT DeviceId, FriendlyName, SerialNumber, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk"));

            using var results = searcher.Get();
            foreach (ManagementObject disk in results)
            {
                using (disk)
                {
                    var item = new DiskHealthItem
                    {
                        Index = Convert.ToUInt32(disk["DeviceId"]),
                        FriendlyName = disk["FriendlyName"]?.ToString() ?? "",
                        SerialNumber = disk["SerialNumber"]?.ToString()?.Trim() ?? "",
                        MediaType = MediaTypeToString(Convert.ToUInt16(disk["MediaType"] ?? (ushort)0)),
                        BusType = BusTypeToString(Convert.ToUInt16(disk["BusType"] ?? (ushort)0)),
                        SizeBytes = disk["Size"] is null ? 0 : Convert.ToInt64(disk["Size"]),
                        Status = HealthStatusFromWmi(Convert.ToUInt16(disk["HealthStatus"] ?? (ushort)5)),
                        Source = "WMI",
                    };

                    items.Add(item);
                }
            }
        }
        catch
        {
            // WMI namespace Storage không khả dụng (hiếm) - trả danh sách rỗng, UI sẽ báo lỗi phù hợp.
        }

        ApplyReliabilityCountersViaPowerShell(items);

        if (useAdvancedFallback)
        {
            // Temp/Wear thường đã có qua WMI, nhưng PowerOnHours thường bị thiếu vì driver NVMe chuẩn của
            // Windows không luôn điền field này - vẫn thử đọc trực tiếp log NVMe để bù vào.
            foreach (var item in items.Where(i => i.TemperatureC is null || item2WearMissing(i) || i.PowerOnHours is null))
            {
                try
                {
                    if (TryReadNvmeHealthLog(item.DevicePath, out int tempC, out byte percentUsed, out ulong powerOnHours))
                    {
                        item.TemperatureC ??= tempC;
                        item.WearPercentUsed ??= percentUsed;
                        item.PowerOnHours ??= powerOnHours;
                        item.Source = item.ReliabilityCounterAvailable ? "WMI + NVMe Passthrough (nâng cao)" : "NVMe Passthrough (nâng cao)";
                    }
                }
                catch { /* best-effort: ổ bị Intel VMD/RST ẩn hoàn toàn sẽ luôn thất bại ở đây */ }
            }
        }

        return items.OrderBy(i => i.Index).ToList();
    });

    private static bool item2WearMissing(DiskHealthItem i) => i.WearPercentUsed is null;

    /// <summary>Lấy Temperature/Wear/PowerOnHours/lỗi đọc-ghi qua lệnh PowerShell Get-StorageReliabilityCounter.
    /// Lớp MSFT_StorageReliabilityCounter chỉ hoạt động ổn định qua stack CIM/MI mà PowerShell dùng - gọi
    /// InvokeMethod qua System.Management (WMI COM cổ điển) trả lỗi "Invalid method" dù đã elevated, nên
    /// phải shell ra powershell.exe thay vì tự truy vấn WMI trực tiếp cho phần này.</summary>
    private static void ApplyReliabilityCountersViaPowerShell(List<DiskHealthItem> items)
    {
        if (items.Count == 0) return;

        try
        {
            const string script =
                "Get-PhysicalDisk | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue | " +
                "Select-Object DeviceId,Temperature,Wear,PowerOnHours,ReadErrorsUncorrected,WriteErrorsUncorrected | " +
                "ConvertTo-Json -Compress";

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -Command \"{script}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return;
            var errTask = p.StandardError.ReadToEndAsync();
            string stdout = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(); } catch { }
                return;
            }
            _ = errTask.GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(stdout)) return;

            using var doc = JsonDocument.Parse(stdout);
            var root = doc.RootElement;
            var elements = root.ValueKind == JsonValueKind.Array
                ? root.EnumerateArray().ToList()
                : new List<JsonElement> { root };

            foreach (var el in elements)
            {
                if (!el.TryGetProperty("DeviceId", out var deviceIdProp)) continue;
                uint deviceId;
                if (deviceIdProp.ValueKind == JsonValueKind.Number && deviceIdProp.TryGetUInt32(out var numId))
                    deviceId = numId;
                else if (deviceIdProp.ValueKind == JsonValueKind.String && uint.TryParse(deviceIdProp.GetString(), out var strId))
                    deviceId = strId;
                else
                    continue;

                var item = items.FirstOrDefault(i => i.Index == deviceId);
                if (item == null) continue;

                item.ReliabilityCounterAvailable = true;
                item.Source = "WMI (Get-StorageReliabilityCounter)";

                if (TryGetJsonUInt(el, "Temperature", out ulong temp) && temp > 0) item.TemperatureC = (int)temp;
                if (TryGetJsonUInt(el, "Wear", out ulong wear) && wear <= 100) item.WearPercentUsed = (byte)wear;
                if (TryGetJsonUInt(el, "PowerOnHours", out ulong poh)) item.PowerOnHours = poh;
                if (TryGetJsonUInt(el, "ReadErrorsUncorrected", out ulong reu)) item.ReadErrorsUncorrected = reu;
                if (TryGetJsonUInt(el, "WriteErrorsUncorrected", out ulong weu)) item.WriteErrorsUncorrected = weu;
            }
        }
        catch
        {
            // Không có PowerShell Storage module hoặc lỗi khác - để nguyên "-", không chặn phần còn lại.
        }
    }

    private static bool TryGetJsonUInt(JsonElement el, string prop, out ulong value)
    {
        value = 0;
        if (!el.TryGetProperty(prop, out var p) || p.ValueKind != JsonValueKind.Number) return false;
        return p.TryGetUInt64(out value);
    }

    private static string MediaTypeToString(ushort value) => value switch
    {
        3 => "HDD",
        4 => "SSD",
        5 => "SCM",
        _ => Strings.T("Không rõ", "Unknown"),
    };

    // Theo tài liệu Microsoft cho MSFT_PhysicalDisk.BusType (khác với Win32_DiskDrive.InterfaceType).
    private static string BusTypeToString(ushort value) => value switch
    {
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "1394",
        5 => "SSA",
        6 => "Fibre Channel",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        15 => "Virtual",
        16 => "Storage Spaces",
        17 => "NVMe",
        _ => Strings.T("Khác", "Other"),
    };

    private static DiskHealthStatus HealthStatusFromWmi(ushort value) => value switch
    {
        0 => DiskHealthStatus.Healthy,
        1 => DiskHealthStatus.Warning,
        2 => DiskHealthStatus.Unhealthy,
        _ => DiskHealthStatus.Unknown,
    };

    // ---------------------------------------------------------------- NVMe passthrough nâng cao

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFile(string filename, uint access, uint share, IntPtr securityAttrs,
        uint creationDisposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr device, uint ioControlCode,
        byte[] inBuffer, uint inBufferSize, byte[] outBuffer, uint outBufferSize, out uint bytesReturned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x1;
    private const uint FILE_SHARE_WRITE = 0x2;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;

    private const int StorageDeviceProtocolSpecificProperty = 50;
    private const int PropertyStandardQuery = 0;
    private const int ProtocolTypeNvme = 3;
    private const int NVMeDataTypeLogPage = 2;
    private const int NvmeLogPageHealthInfo = 0x02;

    /// <summary>Đọc trực tiếp NVMe Health Information Log Page qua IOCTL_STORAGE_QUERY_PROPERTY chuẩn của
    /// Windows (public API, không phải IOCTL riêng của Intel) - có thể đọc được ở một số cấu hình mà WMI
    /// StorageReliabilityCounter không hỗ trợ, nhưng vẫn thất bại nếu ổ bị Intel VMD/RST ẩn hoàn toàn.</summary>
    private static bool TryReadNvmeHealthLog(string devicePath, out int tempC, out byte percentUsed, out ulong powerOnHours)
    {
        tempC = 0; percentUsed = 0; powerOnHours = 0;

        IntPtr handle = CreateFile(devicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle.ToInt64() == -1) return false;

        try
        {
            // Layout chính xác lấy từ winioctl.h (Windows SDK):
            // STORAGE_PROPERTY_QUERY: PropertyId(4) + QueryType(4) = 8 byte, AdditionalParameters bắt đầu ở offset 8.
            // STORAGE_PROTOCOL_SPECIFIC_DATA (10 DWORD = 40 byte) nằm trong AdditionalParameters, bắt đầu ở offset 8.
            // => dữ liệu log page nằm ở offset tuyệt đối 8 + 40 = 48.
            const int queryHeaderSize = 8;
            const int specificDataSize = 40;
            const int dataAbsoluteOffset = queryHeaderSize + specificDataSize; // 48
            const int logPageSize = 512;
            int totalSize = dataAbsoluteOffset + logPageSize;

            var inBuffer = new byte[totalSize];
            using (var ms = new MemoryStream(inBuffer))
            using (var w = new BinaryWriter(ms))
            {
                w.Write(StorageDeviceProtocolSpecificProperty); // PropertyId (offset 0)
                w.Write(PropertyStandardQuery);                 // QueryType (offset 4)
                // STORAGE_PROTOCOL_SPECIFIC_DATA bắt đầu ở offset 8
                w.Write(ProtocolTypeNvme);                      // ProtocolType (offset 8)
                w.Write(NVMeDataTypeLogPage);                   // DataType (offset 12)
                w.Write(NvmeLogPageHealthInfo);                 // ProtocolDataRequestValue (offset 16)
                w.Write(0);                                     // ProtocolDataRequestSubValue - lower 32-bit offset (offset 20)
                w.Write(specificDataSize);                      // ProtocolDataOffset - tương đối so với đầu struct này (offset 24) = 40
                w.Write(logPageSize);                           // ProtocolDataLength (offset 28)
                w.Write(0);                                     // FixedProtocolReturnData (offset 32)
                w.Write(0);                                     // ProtocolDataRequestSubValue2 - upper 32-bit offset (offset 36)
                w.Write(0);                                     // ProtocolDataRequestSubValue3 - log specific identifier (offset 40)
                w.Write(0);                                     // ProtocolDataRequestSubValue4 (offset 44)
            }

            var outBuffer = new byte[totalSize];
            bool ok = DeviceIoControl(handle, IOCTL_STORAGE_QUERY_PROPERTY, inBuffer, (uint)inBuffer.Length,
                outBuffer, (uint)outBuffer.Length, out _, IntPtr.Zero);
            if (!ok) return false;

            int logOffset = dataAbsoluteOffset;
            // NVMe Health Information Log Page (NVMe spec):
            // offset 1-2: Composite Temperature (Kelvin), offset 5: Percentage Used, offset 128: Power On Hours (128-bit, đọc 8 byte thấp)
            int kelvin = BitConverter.ToUInt16(outBuffer, logOffset + 1);
            if (kelvin <= 0) return false;

            tempC = kelvin - 273;
            percentUsed = outBuffer[logOffset + 5];
            powerOnHours = BitConverter.ToUInt64(outBuffer, logOffset + 128);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}
