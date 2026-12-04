using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using frm_cleanup.UI;

namespace frm_cleanup.Core;

/// <summary>Chia 1 file lớn thành nhiều phần nhỏ (đuôi riêng của tool: ".wcpartNNN"), kèm 1 file manifest
/// ".wcsplit" để biết cách ghép lại đúng thứ tự, đúng tên gốc. Mỗi phần + cả file gốc đều có checksum SHA-256
/// để lúc ghép phát hiện chính xác phần nào bị hỏng (ví dụ lỗi copy qua USB/mạng), không chỉ dựa vào kích thước.</summary>
public static class FileSplitterService
{
    public const string ManifestExtension = ".wcsplit";
    public const string PartExtensionPrefix = ".wcpart";

    private sealed class SplitManifest
    {
        public string OriginalFileName { get; set; } = "";
        public long TotalSizeBytes { get; set; }
        public string TotalSha256 { get; set; } = "";
        public int PartCount { get; set; }
        public List<string> PartFileNames { get; set; } = new();
        public List<string> PartSha256 { get; set; } = new();
    }

    public static string SplitFile(string path, long chunkSizeBytes, Action<string>? onProgress, CancellationToken token)
    {
        string dir = Path.GetDirectoryName(path) ?? "";
        string originalName = Path.GetFileName(path);
        long totalSize = new FileInfo(path).Length;
        int partCount = (int)Math.Max(1, (totalSize + chunkSizeBytes - 1) / chunkSizeBytes);
        int digits = Math.Max(3, partCount.ToString().Length);

        var partNames = new List<string>();
        var partHashes = new List<string>();
        using var totalHasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        using (var inFs = File.OpenRead(path))
        {
            var buffer = new byte[1024 * 1024];
            for (int part = 1; part <= partCount; part++)
            {
                token.ThrowIfCancellationRequested();
                string partName = $"{originalName}{PartExtensionPrefix}{part.ToString().PadLeft(digits, '0')}";
                partNames.Add(partName);
                string partPath = Path.Combine(dir, partName);

                using var partHasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long remaining = chunkSizeBytes;
                using (var outFs = new FileStream(partPath, FileMode.Create, FileAccess.Write))
                {
                    while (remaining > 0)
                    {
                        int toRead = (int)Math.Min(buffer.Length, remaining);
                        int read = inFs.Read(buffer, 0, toRead);
                        if (read == 0) break;
                        outFs.Write(buffer, 0, read);
                        partHasher.AppendData(buffer, 0, read);
                        totalHasher.AppendData(buffer, 0, read);
                        remaining -= read;
                    }
                }
                partHashes.Add(BitConverter.ToString(partHasher.GetHashAndReset()).Replace("-", ""));
                onProgress?.Invoke(Strings.T($"Đã tạo phần {part}/{partCount}: {partName}", $"Created part {part}/{partCount}: {partName}"));
            }
        }

        var manifest = new SplitManifest
        {
            OriginalFileName = originalName,
            TotalSizeBytes = totalSize,
            TotalSha256 = BitConverter.ToString(totalHasher.GetHashAndReset()).Replace("-", ""),
            PartCount = partCount,
            PartFileNames = partNames,
            PartSha256 = partHashes,
        };
        string manifestPath = Path.Combine(dir, originalName + ManifestExtension);
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        return manifestPath;
    }

    public static string MergeParts(string manifestPath, Action<string>? onProgress, CancellationToken token)
    {
        string dir = Path.GetDirectoryName(manifestPath) ?? "";
        var manifest = JsonSerializer.Deserialize<SplitManifest>(File.ReadAllText(manifestPath))
            ?? throw new InvalidDataException(Strings.T("File manifest không hợp lệ.", "Invalid manifest file."));

        foreach (var partName in manifest.PartFileNames)
        {
            if (!File.Exists(Path.Combine(dir, partName)))
                throw new FileNotFoundException(Strings.T($"Thiếu phần: {partName}", $"Missing part: {partName}"), partName);
        }

        string outPath = Path.Combine(dir, manifest.OriginalFileName);
        if (File.Exists(outPath))
        {
            string ext = Path.GetExtension(manifest.OriginalFileName);
            string nameOnly = Path.GetFileNameWithoutExtension(manifest.OriginalFileName);
            outPath = Path.Combine(dir, $"{nameOnly} (merged){ext}");
        }

        using (var outFs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
        using (var totalHasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            var buffer = new byte[1024 * 1024];
            for (int i = 0; i < manifest.PartFileNames.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                string partName = manifest.PartFileNames[i];
                string expectedHash = i < manifest.PartSha256.Count ? manifest.PartSha256[i] : "";

                using var partHasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using (var inFs = File.OpenRead(Path.Combine(dir, partName)))
                {
                    int read;
                    while ((read = inFs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        outFs.Write(buffer, 0, read);
                        partHasher.AppendData(buffer, 0, read);
                        totalHasher.AppendData(buffer, 0, read);
                    }
                }

                string actualHash = BitConverter.ToString(partHasher.GetHashAndReset()).Replace("-", "");
                if (!string.IsNullOrEmpty(expectedHash) && !string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(Strings.T($"Phần \"{partName}\" bị hỏng (checksum không khớp) — file ghép ra sẽ sai dữ liệu.",
                        $"Part \"{partName}\" is corrupted (checksum mismatch) — the merged file would have wrong data."));

                onProgress?.Invoke(Strings.T($"Đã ghép phần {i + 1}/{manifest.PartCount} (checksum khớp)", $"Merged part {i + 1}/{manifest.PartCount} (checksum OK)"));
            }

            long mergedSize = outFs.Length;
            if (mergedSize != manifest.TotalSizeBytes)
                throw new InvalidDataException(Strings.T($"Kích thước sau khi ghép ({mergedSize:N0} bytes) không khớp bản gốc ({manifest.TotalSizeBytes:N0} bytes).",
                    $"Merged size ({mergedSize:N0} bytes) doesn't match the original ({manifest.TotalSizeBytes:N0} bytes)."));

            string totalActualHash = BitConverter.ToString(totalHasher.GetHashAndReset()).Replace("-", "");
            if (!string.IsNullOrEmpty(manifest.TotalSha256) && !string.Equals(totalActualHash, manifest.TotalSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Strings.T("Checksum file ghép không khớp bản gốc.", "Merged file checksum doesn't match the original."));
        }

        return outPath;
    }
}
