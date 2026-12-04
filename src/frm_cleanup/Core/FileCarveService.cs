using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using frm_cleanup.UI;

namespace frm_cleanup.Core;

public enum CarveFileType { Jpg, Png, Pdf, ZipDocx }

/// <summary>Dò tìm file đã xóa bằng cách đọc thẳng sector thô của ổ đĩa và tìm theo signature (file carving) -
/// chỉ còn tác dụng trên HDD, vì SSD có TRIM xóa block vật lý gần như ngay sau khi xóa file nên dữ liệu
/// thường không còn để carve. Không sửa/ghi gì lên ổ nguồn, chỉ đọc và ghi file khôi phục ra thư mục đích.</summary>
public static class FileCarveService
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareReadWrite = 1 | 2;
    private const uint OpenExisting = 3;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    private const int ChunkSize = 4 * 1024 * 1024;
    private const int MaxCarvedFileSize = 80 * 1024 * 1024;

    private sealed class Signature
    {
        public CarveFileType Type;
        public string Ext = "";
        public byte[] Header = Array.Empty<byte>();
        public byte[]? Footer;
        public int FooterTrailBytes;
    }

    private static readonly Signature[] Signatures =
    {
        new() { Type = CarveFileType.Jpg, Ext = ".jpg", Header = new byte[] { 0xFF, 0xD8, 0xFF }, Footer = new byte[] { 0xFF, 0xD9 }, FooterTrailBytes = 2 },
        new() { Type = CarveFileType.Png, Ext = ".png", Header = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, Footer = new byte[] { 0x49, 0x45, 0x4E, 0x44 }, FooterTrailBytes = 8 },
        new() { Type = CarveFileType.Pdf, Ext = ".pdf", Header = new byte[] { 0x25, 0x50, 0x44, 0x46 }, Footer = new byte[] { 0x25, 0x25, 0x45, 0x4F, 0x46 }, FooterTrailBytes = 5 },
        new() { Type = CarveFileType.ZipDocx, Ext = ".zip", Header = new byte[] { 0x50, 0x4B, 0x03, 0x04 }, Footer = new byte[] { 0x50, 0x4B, 0x05, 0x06 }, FooterTrailBytes = 22 },
    };

    public static long GetVolumeSizeBytes(string driveLetter)
    {
        try
        {
            var drive = new DriveInfo(driveLetter.TrimEnd('\\', ':') + ":\\");
            return drive.TotalSize;
        }
        catch { return 0; }
    }

    /// <summary>Quét tuần tự toàn bộ volume tìm theo signature của các loại file đã chọn, ghi file tìm được
    /// ra thư mục đích. Trả về số file khôi phục được.</summary>
    public static int Scan(string driveLetter, IReadOnlySet<CarveFileType> types, string outputFolder,
        Action<long, long, int>? onProgress, CancellationToken token)
    {
        string volumePath = @"\\.\" + driveLetter.TrimEnd('\\', ':') + ":";
        var activeSignatures = Array.FindAll(Signatures, s => types.Contains(s.Type));
        if (activeSignatures.Length == 0) return 0;

        Directory.CreateDirectory(outputFolder);
        long totalSize = GetVolumeSizeBytes(driveLetter);
        int found = 0;

        using var handle = CreateFile(volumePath, GenericRead, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new IOException(Strings.T($"Không mở được ổ đĩa {driveLetter} ở chế độ raw (cần quyền admin).",
                $"Could not open drive {driveLetter} in raw mode (admin rights required)."));

        using var fs = new FileStream(handle, FileAccess.Read);

        int maxHeaderLen = 8;
        var buffer = new byte[ChunkSize];
        long position = 0;
        var carryOver = Array.Empty<byte>();

        while (true)
        {
            token.ThrowIfCancellationRequested();
            int read = fs.Read(buffer, 0, buffer.Length);
            if (read <= 0) break;

            byte[] window = carryOver.Length > 0 ? Concat(carryOver, buffer, read) : SliceCopy(buffer, read);
            long windowStartOffset = position - carryOver.Length;

            foreach (var sig in activeSignatures)
            {
                int searchFrom = 0;
                while (true)
                {
                    int idx = IndexOf(window, sig.Header, searchFrom);
                    if (idx < 0) break;
                    searchFrom = idx + 1;

                    long absoluteStart = windowStartOffset + idx;
                    if (absoluteStart < position && carryOver.Length > 0 && idx + sig.Header.Length <= carryOver.Length)
                        continue; // already matched wholly inside the previous chunk

                    // TryCarveOne tự lưu/khôi phục fs.Position (finally block) nên không cần seek lại ở đây.
                    string? carvedPath = TryCarveOne(fs, absoluteStart, sig, outputFolder, found + 1);
                    if (carvedPath != null)
                    {
                        found++;
                        onProgress?.Invoke(position, totalSize, found);
                    }
                }
            }

            carryOver = window.Length > maxHeaderLen + 32 ? window[^(maxHeaderLen + 32)..] : window;
            position += read;
            onProgress?.Invoke(position, totalSize, found);
        }

        return found;
    }

    private static string? TryCarveOne(FileStream fs, long absoluteStart, Signature sig, string outputFolder, int sequence)
    {
        long originalPos = fs.Position;
        try
        {
            // Align to 512-byte sector boundary for raw volume handles (\\.\X:).
            long alignedStart = absoluteStart & ~511L;
            int skip = (int)(absoluteStart - alignedStart);
            fs.Position = alignedStart;

            var data = new byte[4 * 1024 * 1024];
            using var collected = new MemoryStream();
            int totalRead = 0;

            while (totalRead < MaxCarvedFileSize)
            {
                int toRead = Math.Min(data.Length, MaxCarvedFileSize - totalRead + skip);
                toRead = (toRead + 511) & ~511;
                if (toRead > data.Length) toRead = data.Length;
                int n = fs.Read(data, 0, toRead);
                if (n <= skip) break;
                int payloadCount = Math.Min(n - skip, MaxCarvedFileSize - totalRead);
                collected.Write(data, skip, payloadCount);
                skip = 0;
                totalRead += payloadCount;

                if (sig.Footer != null)
                {
                    var buf = collected.GetBuffer();
                    int searchStart = Math.Max(0, (int)collected.Length - payloadCount - Math.Max(sig.Footer.Length, sig.FooterTrailBytes));
                    int idx = IndexOf(buf, (int)collected.Length, sig.Footer, searchStart);
                    if (idx >= 0)
                    {
                        int totalLen = idx + sig.FooterTrailBytes;
                        if (totalLen > collected.Length) continue; // chưa đọc đủ phần đuôi, đọc thêm
                        string ext = sig.Ext;
                        string outPath = Path.Combine(outputFolder, $"recovered_{sequence:D5}{ext}");
                        File.WriteAllBytes(outPath, buf[..totalLen]);
                        return outPath;
                    }
                }
            }

            // Không thấy footer (hoặc loại file không có footer rõ) - vẫn lưu lại tối đa đã đọc, đánh dấu để user tự kiểm tra.
            if (sig.Footer == null || totalRead >= MaxCarvedFileSize)
            {
                string outPath = Path.Combine(outputFolder, $"recovered_{sequence:D5}_partial{sig.Ext}");
                File.WriteAllBytes(outPath, collected.ToArray());
                return outPath;
            }
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            fs.Position = originalPos;
        }
    }

    private static byte[] Concat(byte[] a, byte[] b, int bLen)
    {
        var result = new byte[a.Length + bLen];
        Buffer.BlockCopy(a, 0, result, 0, a.Length);
        Buffer.BlockCopy(b, 0, result, a.Length, bLen);
        return result;
    }

    private static byte[] SliceCopy(byte[] src, int len)
    {
        var result = new byte[len];
        Buffer.BlockCopy(src, 0, result, 0, len);
        return result;
    }

    private static int IndexOf(byte[] haystack, byte[] needle, int startFrom) => IndexOf(haystack, haystack.Length, needle, startFrom);

    private static int IndexOf(byte[] haystack, int haystackLen, byte[] needle, int startFrom)
    {
        if (startFrom < 0) startFrom = 0;
        int last = haystackLen - needle.Length;
        for (int i = startFrom; i <= last; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j]) { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }
}
