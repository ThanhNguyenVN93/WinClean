using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public readonly record struct DiskBenchmarkResult(double WriteMbPerSec, double ReadMbPerSec);

/// <summary>
/// Đo tốc độ đọc/ghi ổ đĩa ước lượng nhanh (không phải benchmark chuyên sâu kiểu CrystalDiskMark —
/// chỉ ghi/đọc tuần tự 1 file test để người dùng có con số tham khảo tương đối giữa các ổ).
/// </summary>
public static class DiskBenchmarkService
{
    private const int TestFileSizeMb = 256;
    private const int BufferSizeBytes = 1024 * 1024; // 1 MB

    public static Task<DiskBenchmarkResult> RunAsync(string driveRoot)
    {
        return Task.Run(() =>
        {
            string testFile = Path.Combine(driveRoot, $"winclean_bench_{Guid.NewGuid():N}.tmp");
            var buffer = new byte[BufferSizeBytes];
            new Random().NextBytes(buffer); // dữ liệu ngẫu nhiên, tránh bị nén/tối ưu giả tạo bởi 1 số driver

            try
            {
                // Ghi: dùng WriteThrough để bắt ghi thẳng xuống đĩa thay vì chỉ vào cache RAM — số liệu sát thực tế hơn.
                double writeMbps;
                var sw = Stopwatch.StartNew();
                using (var fs = new FileStream(testFile, FileMode.Create, FileAccess.Write, FileShare.None, BufferSizeBytes, FileOptions.WriteThrough))
                {
                    int written = 0;
                    while (written < TestFileSizeMb)
                    {
                        fs.Write(buffer, 0, buffer.Length);
                        written++;
                    }
                    fs.Flush(true);
                }
                sw.Stop();
                writeMbps = sw.Elapsed.TotalSeconds > 0 ? TestFileSizeMb / sw.Elapsed.TotalSeconds : 0;

                // Đọc: mở lại với FlagNoBuffering-tương-đương bằng cách đọc file vừa ghi (OS có thể cache 1 phần —
                // số liệu đọc vì vậy có thể cao hơn thực tế trên ổ rất chậm, đã ghi rõ trong UI là ước lượng).
                double readMbps;
                sw.Restart();
                using (var fs = new FileStream(testFile, FileMode.Open, FileAccess.Read, FileShare.None, BufferSizeBytes, FileOptions.SequentialScan))
                {
                    int read;
                    do { read = fs.Read(buffer, 0, buffer.Length); } while (read > 0);
                }
                sw.Stop();
                readMbps = sw.Elapsed.TotalSeconds > 0 ? TestFileSizeMb / sw.Elapsed.TotalSeconds : 0;

                return new DiskBenchmarkResult(writeMbps, readMbps);
            }
            finally
            {
                try { if (File.Exists(testFile)) File.Delete(testFile); } catch { }
            }
        });
    }
}
