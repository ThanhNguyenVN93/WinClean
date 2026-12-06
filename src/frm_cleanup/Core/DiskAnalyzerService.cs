using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup.Core;

public sealed class DiskNode
{
    public string Name { get; init; } = "";
    public string FullPath { get; init; } = "";
    public bool IsDirectory { get; init; }
    public bool IsAggregate { get; init; } // pseudo "N loose files" node
    public long SizeBytes { get; set; }
    public List<DiskNode> Children { get; } = new();
}

public static class DiskAnalyzerService
{
    private const int MaxIndividualFilesPerFolder = 500;

    // Giới hạn số thư mục quét song song. Không nên để quá cao: mỗi thư mục song song tốn 1 Task + 1 thread-pool slot,
    // với cây sâu/rộng (node_modules, AppData...) hàng trăm nghìn Task sẽ làm tràn thread-pool và CHẬM hơn quét ít luồng.
    private static readonly SemaphoreSlim Gate = new(Math.Max(8, Environment.ProcessorCount * 2));

    // Chỉ tách Task song song ở các cấp thư mục đầu (nơi số lượng thư mục con còn ít) — các cấp sâu hơn quét tuần tự
    // ngay trong Task của thư mục cha, giống cách WinDirStat/TreeSize giới hạn độ sâu song song để tránh bùng nổ số luồng.
    private const int MaxParallelDepth = 3;

    public static Task<DiskNode> ScanAsync(string rootPath, CancellationToken token, Action<string>? onProgress = null)
    {
        // Task.Run bắt buộc chạy trên thread pool: "await" trên một Task đã hoàn tất ngay (semaphore còn chỗ trống)
        // sẽ KHÔNG nhường luồng, nên nếu gọi trực tiếp từ UI thread, cả cây đệ quy có thể chạy đồng bộ ngay trên UI thread → đơ app.
        return Task.Run(async () =>
        {
            // Ưu tiên quét siêu nhanh bằng WizTree CLI (đọc trực tiếp NTFS MFT) nếu người dùng có đặt wiztree64.exe
            // cạnh WinClean.exe hoặc trong thư mục Tools. Không tìm thấy/lỗi gì cũng rơi về bộ quét .NET bên dưới.
            onProgress?.Invoke(Strings.T("Đang chuẩn bị...", "Preparing..."));
            if (MftScanner.TryScanDriveTree(rootPath, token, out var mftRoot) && mftRoot != null)
            {
                static DiskNode ConvertMftNode(MftScanner.MftNode m, string parentPath)
                {
                    string fullPath = string.IsNullOrEmpty(parentPath) ? m.FullPath : Path.Combine(parentPath, m.Name);
                    var dn = new DiskNode
                    {
                        Name = m.Name,
                        FullPath = fullPath,
                        IsDirectory = m.IsDirectory,
                        SizeBytes = m.Size
                    };
                    foreach (var child in m.Children.OrderByDescending(c => c.Size))
                    {
                        dn.Children.Add(ConvertMftNode(child, fullPath));
                    }
                    return dn;
                }

                var rootNode = ConvertMftNode(mftRoot, "");
                AggregateLooseFiles(rootNode);
                return rootNode;
            }

            var wizResult = await WizTreeScanner.ScanAsync(rootPath, token);
            if (wizResult != null)
            {
                AggregateLooseFiles(wizResult);
                return wizResult;
            }

            string name = Path.GetFileName(rootPath.TrimEnd('\\'));
            return await BuildNodeAsync(rootPath, string.IsNullOrEmpty(name) ? rootPath : name, token, onProgress, depth: 0);
        }, token);
    }

    private static void AggregateLooseFiles(DiskNode node)
    {
        var fileChildren = node.Children.Where(c => !c.IsDirectory).ToList();
        if (fileChildren.Count > MaxIndividualFilesPerFolder)
        {
            long sum = fileChildren.Sum(f => f.SizeBytes);
            foreach (var f in fileChildren) node.Children.Remove(f);
            node.Children.Add(new DiskNode
            {
                Name = Strings.T($"📄 {fileChildren.Count} file lẻ", $"📄 {fileChildren.Count} loose files"),
                FullPath = node.FullPath,
                IsDirectory = false,
                IsAggregate = true,
                SizeBytes = sum,
            });
        }

        foreach (var dir in node.Children.Where(c => c.IsDirectory).ToList())
            AggregateLooseFiles(dir);

        node.Children.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
    }

    private static async Task<DiskNode> BuildNodeAsync(string path, string name, CancellationToken token, Action<string>? onProgress, int depth)
    {
        token.ThrowIfCancellationRequested();
        // Chỉ báo tiến trình ở 2 cấp đầu (ổ đĩa + thư mục con trực tiếp) để tránh dội quá nhiều cập nhật UI mà không tăng tốc độ thực.
        if (depth <= 1) onProgress?.Invoke(path);

        var node = new DiskNode { Name = name, FullPath = path, IsDirectory = true };

        // Liệt kê thư mục con + file trong 1 lần quét (FindFirstFile/FindNextFile của Win32) thay vì 2 lần riêng (EnumerateDirectories
        // rồi EnumerateFiles) — và dùng trực tiếp FileSystemInfo đã có sẵn Length/Attributes từ lần quét đó, KHÔNG gọi thêm
        // "new FileInfo(path).Length" cho từng file (mỗi lần gọi là 1 lệnh stat() riêng biệt → gấp đôi số truy cập đĩa, đây là
        // nguyên nhân chính khiến quét chậm hơn các tool như WinDirStat/Glary dù đã tăng số luồng song song).
        List<DirectoryInfo> subDirs = new();
        List<FileSystemInfo> files = new();
        try
        {
            foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.Directory) != 0) subDirs.Add((DirectoryInfo)entry);
                else files.Add(entry);
            }
        }
        catch
        {
            return node; // inaccessible — keep as empty 0-byte node rather than failing the whole scan
        }

        if (depth < MaxParallelDepth)
        {
            var childTasks = subDirs.Select(dir => Task.Run(async () =>
            {
                token.ThrowIfCancellationRequested();
                await Gate.WaitAsync(token);
                try
                {
                    return await BuildNodeAsync(dir.FullName, dir.Name, token, onProgress, depth + 1);
                }
                catch (OperationCanceledException) { throw; }
                catch { return null; } // skip inaccessible subdirectory
                finally { Gate.Release(); }
            }, token)).ToList();

            var children = await Task.WhenAll(childTasks);
            foreach (var child in children)
            {
                if (child is null) continue;
                node.Children.Add(child);
                node.SizeBytes += child.SizeBytes;
            }
        }
        else
        {
            // Quét tuần tự, không spawn Task mới — tránh bùng nổ số luồng ở các cấp sâu.
            foreach (var dir in subDirs)
            {
                token.ThrowIfCancellationRequested();
                DiskNode? child;
                try { child = await BuildNodeAsync(dir.FullName, dir.Name, token, onProgress, depth + 1); }
                catch (OperationCanceledException) { throw; }
                catch { child = null; }
                if (child is null) continue;
                node.Children.Add(child);
                node.SizeBytes += child.SizeBytes;
            }
        }

        long looseFilesSize = 0;
        int looseFilesCount = files.Count;
        foreach (var file in files)
            looseFilesSize += ((FileInfo)file).Length;

        bool aggregate = looseFilesCount > MaxIndividualFilesPerFolder;
        if (!aggregate)
        {
            foreach (var file in files)
                node.Children.Add(new DiskNode { Name = file.Name, FullPath = file.FullName, IsDirectory = false, SizeBytes = ((FileInfo)file).Length });
        }
        else if (looseFilesCount > 0)
        {
            node.Children.Add(new DiskNode
            {
                Name = Strings.T($"📄 {looseFilesCount} file lẻ", $"📄 {looseFilesCount} loose files"),
                FullPath = path,
                IsDirectory = false,
                IsAggregate = true,
                SizeBytes = looseFilesSize,
            });
        }

        node.SizeBytes += looseFilesSize;
        node.Children.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
        return node;
    }

    public static bool DeleteNode(DiskNode node)
    {
        if (node.IsAggregate) return false;
        try
        {
            if (node.IsDirectory)
            {
                if (Directory.Exists(node.FullPath)) Directory.Delete(node.FullPath, recursive: true);
            }
            else
            {
                if (File.Exists(node.FullPath)) File.Delete(node.FullPath);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
