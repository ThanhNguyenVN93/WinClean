using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace frm_cleanup.Core;

public sealed class EmptyFolderInfo
{
    public string Path { get; init; } = "";
    public DateTime LastModified { get; init; }
}

public static class EmptyFolderFinderService
{
    private static readonly HashSet<string> SkipNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$RECYCLE.BIN", "System Volume Information", ".git",
    };

    /// <summary>Quét đệ quy, trả về các thư mục "rỗng" (không chứa file nào ở bất kỳ cấp con nào) —
    /// chỉ lấy thư mục ở cấp cao nhất thỏa điều kiện, vì xóa nó sẽ xóa luôn các thư mục con rỗng bên trong.</summary>
    public static List<EmptyFolderInfo> FindEmptyFolders(string root, CancellationToken token)
    {
        var result = new List<EmptyFolderInfo>();
        ScanDirectory(root, result, token);
        return result;
    }

    /// <summary>Trả về true nếu thư mục này (và toàn bộ cây con) không chứa file nào — tức là "rỗng" theo nghĩa rộng.</summary>
    private static bool ScanDirectory(string dir, List<EmptyFolderInfo> result, CancellationToken token)
    {
        if (token.IsCancellationRequested) return false;

        string name = Path.GetFileName(dir);
        if (SkipNames.Contains(name)) return false;

        try
        {
            var attrs = File.GetAttributes(dir);
            if (attrs.HasFlag(FileAttributes.ReparsePoint)) return false;

            bool hasAnyFile = false;
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                hasAnyFile = true;
                break;
            }

            bool allSubfoldersEmpty = true;
            foreach (var subDir in Directory.EnumerateDirectories(dir))
            {
                if (token.IsCancellationRequested) return false;
                if (!ScanDirectory(subDir, result, token))
                    allSubfoldersEmpty = false;
            }

            bool isEmpty = !hasAnyFile && allSubfoldersEmpty;
            bool isDriveRoot = string.Equals(
                Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                (Path.GetPathRoot(dir) ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
            if (isEmpty && !isDriveRoot)
            {
                // Chỉ thêm vào kết quả nếu chưa có thư mục con nào của nó được thêm (tránh trùng lặp lồng nhau).
                result.RemoveAll(e => e.Path.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                result.Add(new EmptyFolderInfo { Path = dir, LastModified = Directory.GetLastWriteTime(dir) });
            }
            return isEmpty;
        }
        catch
        {
            return false;
        }
    }

    public static void DeleteFolder(string path)
    {
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string root = (Path.GetPathRoot(full) ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Cannot delete a drive root directory.");
        Directory.Delete(path, recursive: true);
    }
}
