using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace frm_cleanup.Core;

internal static class MftScanner
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint FILE_SHARE_DELETE = 0x00000004;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    private const uint FSCTL_ENUM_USN_DATA = 0x000900B3;
    private const uint FSCTL_QUERY_USN_JOURNAL = 0x000900F4;
    private const int FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct MFT_ENUM_DATA_V0
    {
        public ulong StartFileReferenceNumber;
        public long LowUsn;
        public long HighUsn;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct USN_JOURNAL_DATA_V0
    {
        public ulong UsnJournalID;
        public long FirstUsn;
        public long NextUsn;
        public long LowestValidUsn;
        public long MaxUsn;
        public ulong MaximumSize;
        public ulong AllocationDelta;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct FILE_ID_DESCRIPTOR
    {
        [FieldOffset(0)] public uint dwSize;
        [FieldOffset(4)] public uint Type; // 0 = FileIdType
        [FieldOffset(8)] public long FileId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_STANDARD_INFO
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref MFT_ENUM_DATA_V0 lpInBuffer,
        int nInBufferSize,
        IntPtr lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        int nInBufferSize,
        out USN_JOURNAL_DATA_V0 lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle OpenFileById(
        SafeFileHandle hVolumeHint,
        ref FILE_ID_DESCRIPTOR lpFileId,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwFlagsAndAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle hFile,
        int fileInformationClass, // 1 = FileStandardInfo
        out FILE_STANDARD_INFO lpFileInformation,
        int dwBufferSize);

    public sealed record MftEntry(ulong Id, ulong ParentId, string Name, bool IsDirectory);

    public sealed class MftNode
    {
        public string Name { get; init; } = "";
        public string FullPath { get; init; } = "";
        public bool IsDirectory { get; init; }
        public long Size { get; set; }
        public List<MftNode> Children { get; } = new();
    }

    public static bool TryScanDriveTree(string rootPath, CancellationToken token, out MftNode? rootNode)
    {
        rootNode = null;
        if (string.IsNullOrWhiteSpace(rootPath))
            return false;

        var normalizedRoot = Path.GetFullPath(rootPath).TrimEnd('\\');
        if (normalizedRoot.Length != 2 || normalizedRoot[1] != ':')
            return false;

        var driveLetter = char.ToUpperInvariant(normalizedRoot[0]);
        var driveInfo = new DriveInfo(driveLetter.ToString());
        if (!driveInfo.IsReady || !string.Equals(driveInfo.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            return false;

        using var volHandle = CreateFileW(
            $@"\\.\{driveLetter}:",
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            IntPtr.Zero,
            OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (volHandle.IsInvalid)
            return false;

        long maxUsn = long.MaxValue;
        if (DeviceIoControl(volHandle, FSCTL_QUERY_USN_JOURNAL, IntPtr.Zero, 0, out var journal, Marshal.SizeOf<USN_JOURNAL_DATA_V0>(), out _, IntPtr.Zero))
        {
            maxUsn = journal.NextUsn;
        }

        var entries = new Dictionary<ulong, MftEntry>(65536);
        const int bufferSize = 64 * 1024;
        var buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            var med = new MFT_ENUM_DATA_V0
            {
                StartFileReferenceNumber = 0,
                LowUsn = 0,
                HighUsn = maxUsn
            };

            while (DeviceIoControl(volHandle, FSCTL_ENUM_USN_DATA, ref med, Marshal.SizeOf<MFT_ENUM_DATA_V0>(), buffer, bufferSize, out int bytesReturned, IntPtr.Zero))
            {
                token.ThrowIfCancellationRequested();
                if (bytesReturned <= 8) break;

                med.StartFileReferenceNumber = (ulong)Marshal.ReadInt64(buffer, 0);
                int offset = 8;

                while (offset < bytesReturned)
                {
                    int recordLen = Marshal.ReadInt32(buffer, offset);
                    if (recordLen <= 0) break;

                    ulong fileRef = (ulong)Marshal.ReadInt64(buffer, offset + 8);
                    ulong parentRef = (ulong)Marshal.ReadInt64(buffer, offset + 16);
                    uint attrs = (uint)Marshal.ReadInt32(buffer, offset + 52);
                    ushort nameLen = (ushort)Marshal.ReadInt16(buffer, offset + 56);
                    ushort nameOffset = (ushort)Marshal.ReadInt16(buffer, offset + 58);

                    string name = Marshal.PtrToStringUni(buffer + offset + nameOffset, nameLen / 2) ?? "";
                    bool isDir = (attrs & FILE_ATTRIBUTE_DIRECTORY) != 0;

                    entries[fileRef] = new MftEntry(fileRef, parentRef, name, isDir);
                    offset += recordLen;
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        if (entries.Count == 0)
            return false;

        const ulong MFT_INDEX_MASK = 0x0000FFFFFFFFFFFF;
        ulong rootId = entries.Values
            .FirstOrDefault(e => (e.ParentId & MFT_INDEX_MASK) == 5)?.ParentId ?? 0;
        if (rootId == 0)
        {
            rootId = entries.Values.FirstOrDefault(e => !entries.ContainsKey(e.ParentId))?.ParentId ?? 0x0005000000000005;
        }

        var fileIds = new List<ulong>(entries.Count);
        foreach (var e in entries.Values)
        {
            token.ThrowIfCancellationRequested();
            if (!e.IsDirectory && (e.Id & MFT_INDEX_MASK) >= 24)
                fileIds.Add(e.Id);
        }

        var fileSizes = new System.Collections.Concurrent.ConcurrentDictionary<ulong, long>();
        var parallelOptions = new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = Environment.ProcessorCount
        };

        Parallel.ForEach(fileIds, parallelOptions, fileId =>
        {
            var fid = new FILE_ID_DESCRIPTOR
            {
                dwSize = (uint)Marshal.SizeOf<FILE_ID_DESCRIPTOR>(),
                Type = 0,
                FileId = (long)fileId
            };

            using var fh = OpenFileById(volHandle, ref fid, 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero, FILE_FLAG_BACKUP_SEMANTICS);
            if (!fh.IsInvalid && GetFileInformationByHandleEx(fh, 1, out var info, Marshal.SizeOf<FILE_STANDARD_INFO>()))
            {
                fileSizes[fileId] = info.EndOfFile;
            }
        });

        var rootPrefix = $"{driveLetter}:\\";
        rootNode = new MftNode
        {
            Name = rootPrefix,
            FullPath = rootPrefix,
            IsDirectory = true
        };

        var nodes = new Dictionary<ulong, MftNode>(entries.Count)
        {
            [rootId] = rootNode
        };

        // Create nodes for all valid entries
        foreach (var e in entries.Values)
        {
            if ((e.Id & MFT_INDEX_MASK) < 24 || e.Id == rootId) continue;
            if (e.ParentId == rootId && e.Name.StartsWith('$')) continue;

            nodes[e.Id] = new MftNode
            {
                Name = e.Name,
                FullPath = e.Name, // resolved below
                IsDirectory = e.IsDirectory,
                Size = e.IsDirectory ? 0 : fileSizes.GetValueOrDefault(e.Id)
            };
        }

        // Link children to parents
        foreach (var e in entries.Values)
        {
            if (!nodes.TryGetValue(e.Id, out var node) || e.Id == rootId) continue;
            if (nodes.TryGetValue(e.ParentId, out var parent))
            {
                parent.Children.Add(node);
            }
        }

        // Compute folder sizes & full paths bottom-up / top-down
        static long ComputeSizesAndPaths(MftNode node, string currentPath)
        {
            long total = node.IsDirectory ? 0 : node.Size;
            foreach (var child in node.Children)
            {
                var childPath = Path.Combine(currentPath, child.Name);
                var updated = new MftNode
                {
                    Name = child.Name,
                    FullPath = childPath,
                    IsDirectory = child.IsDirectory,
                    Size = child.Size
                };
                if (child.Children.Count > 0)
                    updated.Children.AddRange(child.Children);

                total += ComputeSizesAndPaths(updated, childPath);
                child.Size = updated.Size;
            }
            node.Size = total;
            return total;
        }

        ComputeSizesAndPaths(rootNode, rootPrefix);
        return true;
    }

    public static bool TryScanDrive(string rootPath, CancellationToken token, out List<(string Name, string FullPath, bool IsDirectory, long Size)> topLevelItems)
    {
        topLevelItems = new();
        if (string.IsNullOrWhiteSpace(rootPath))
            return false;

        var normalizedRoot = Path.GetFullPath(rootPath).TrimEnd('\\');
        if (normalizedRoot.Length != 2 || normalizedRoot[1] != ':')
            return false;

        var driveLetter = char.ToUpperInvariant(normalizedRoot[0]);
        var driveInfo = new DriveInfo(driveLetter.ToString());
        if (!driveInfo.IsReady || !string.Equals(driveInfo.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            return false;

        using var volHandle = CreateFileW(
            $@"\\.\{driveLetter}:",
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            IntPtr.Zero,
            OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (volHandle.IsInvalid)
            return false;

        long maxUsn = long.MaxValue;
        if (DeviceIoControl(volHandle, FSCTL_QUERY_USN_JOURNAL, IntPtr.Zero, 0, out var journal, Marshal.SizeOf<USN_JOURNAL_DATA_V0>(), out _, IntPtr.Zero))
        {
            maxUsn = journal.NextUsn;
        }

        var entries = new Dictionary<ulong, MftEntry>(65536);
        const int bufferSize = 64 * 1024;
        var buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            var med = new MFT_ENUM_DATA_V0
            {
                StartFileReferenceNumber = 0,
                LowUsn = 0,
                HighUsn = maxUsn
            };

            while (DeviceIoControl(volHandle, FSCTL_ENUM_USN_DATA, ref med, Marshal.SizeOf<MFT_ENUM_DATA_V0>(), buffer, bufferSize, out int bytesReturned, IntPtr.Zero))
            {
                token.ThrowIfCancellationRequested();
                if (bytesReturned <= 8) break;

                med.StartFileReferenceNumber = (ulong)Marshal.ReadInt64(buffer, 0);
                int offset = 8;

                while (offset < bytesReturned)
                {
                    int recordLen = Marshal.ReadInt32(buffer, offset);
                    if (recordLen <= 0) break;

                    ulong fileRef = (ulong)Marshal.ReadInt64(buffer, offset + 8);
                    ulong parentRef = (ulong)Marshal.ReadInt64(buffer, offset + 16);
                    uint attrs = (uint)Marshal.ReadInt32(buffer, offset + 52);
                    ushort nameLen = (ushort)Marshal.ReadInt16(buffer, offset + 56);
                    ushort nameOffset = (ushort)Marshal.ReadInt16(buffer, offset + 58);

                    string name = Marshal.PtrToStringUni(buffer + offset + nameOffset, nameLen / 2) ?? "";
                    bool isDir = (attrs & FILE_ATTRIBUTE_DIRECTORY) != 0;

                    entries[fileRef] = new MftEntry(fileRef, parentRef, name, isDir);
                    offset += recordLen;
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        if (entries.Count == 0)
            return false;

        const ulong MFT_INDEX_MASK = 0x0000FFFFFFFFFFFF;

        // Find root directory ID (MFT index 5, or an entry whose parent is itself)
        ulong rootId = entries.Values
            .FirstOrDefault(e => (e.ParentId & MFT_INDEX_MASK) == 5)?.ParentId ?? 0;
        if (rootId == 0)
        {
            rootId = entries.Values.FirstOrDefault(e => !entries.ContainsKey(e.ParentId))?.ParentId ?? 0x0005000000000005;
        }

        // Map every entry to its top-level ancestor under rootId
        var topAncestorCache = new Dictionary<ulong, ulong>(entries.Count);
        ulong GetTopAncestor(ulong id)
        {
            if (topAncestorCache.TryGetValue(id, out var cached)) return cached;
            var cur = id;
            int depth = 0;
            while (entries.TryGetValue(cur, out var e) && depth++ < 64)
            {
                if (e.ParentId == rootId)
                {
                    topAncestorCache[id] = cur;
                    return cur;
                }
                if (e.ParentId == cur) break;
                cur = e.ParentId;
            }
            topAncestorCache[id] = 0;
            return 0;
        }

        var workItems = new List<(ulong FileId, ulong TopId)>(entries.Count);
        foreach (var e in entries.Values)
        {
            token.ThrowIfCancellationRequested();
            if (e.IsDirectory) continue;
            if ((e.Id & MFT_INDEX_MASK) < 24) continue; // Skip NTFS metadata files ($MFT, $LogFile, etc.)

            var topId = GetTopAncestor(e.Id);
            if (topId != 0)
            {
                workItems.Add((e.Id, topId));
            }
        }

        var sizeByTop = new System.Collections.Concurrent.ConcurrentDictionary<ulong, long>();
        var parallelOptions = new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = Environment.ProcessorCount
        };

        Parallel.ForEach(
            workItems,
            parallelOptions,
            () => new Dictionary<ulong, long>(),
            (item, _, localMap) =>
            {
                var fid = new FILE_ID_DESCRIPTOR
                {
                    dwSize = (uint)Marshal.SizeOf<FILE_ID_DESCRIPTOR>(),
                    Type = 0,
                    FileId = (long)item.FileId
                };

                using var fh = OpenFileById(volHandle, ref fid, 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero, FILE_FLAG_BACKUP_SEMANTICS);
                if (!fh.IsInvalid && GetFileInformationByHandleEx(fh, 1, out var info, Marshal.SizeOf<FILE_STANDARD_INFO>()))
                {
                    localMap[item.TopId] = localMap.GetValueOrDefault(item.TopId) + info.EndOfFile;
                }
                return localMap;
            },
            localMap =>
            {
                foreach (var kv in localMap)
                {
                    sizeByTop.AddOrUpdate(kv.Key, kv.Value, (_, existing) => existing + kv.Value);
                }
            });

        var rootPrefix = $"{driveLetter}:\\";
        foreach (var e in entries.Values.Where(x => x.ParentId == rootId && (x.Id & MFT_INDEX_MASK) >= 24 && !x.Name.StartsWith('$')))
        {
            long sz = sizeByTop.GetValueOrDefault(e.Id);
            topLevelItems.Add((e.Name, Path.Combine(rootPrefix, e.Name), e.IsDirectory, sz));
        }

        return true;
    }

    public static List<(string Name, string FullPath, bool IsDirectory, long Size)> ScanTopLevel(string rootPath, CancellationToken token)
    {
        if (TryScanDrive(rootPath, token, out var mftItems))
            return mftItems;

        var results = new System.Collections.Concurrent.ConcurrentBag<(string Name, string FullPath, bool IsDirectory, long Size)>();
        var rootDir = new DirectoryInfo(rootPath);
        if (!rootDir.Exists)
            return new List<(string Name, string FullPath, bool IsDirectory, long Size)>();

        var enumOptions = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        var subOptions = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        var parallelOptions = new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = Environment.ProcessorCount
        };

        Parallel.ForEach(rootDir.EnumerateFileSystemInfos("*", enumOptions), parallelOptions, entry =>
        {
            token.ThrowIfCancellationRequested();
            if (entry is FileInfo fi)
            {
                results.Add((fi.Name, fi.FullName, false, fi.Length));
            }
            else if (entry is DirectoryInfo di)
            {
                long dirSize = 0;
                foreach (var file in di.EnumerateFiles("*", subOptions))
                {
                    token.ThrowIfCancellationRequested();
                    dirSize += file.Length;
                }
                results.Add((di.Name, di.FullName, true, dirSize));
            }
        });

        return results.ToList();
    }
}

