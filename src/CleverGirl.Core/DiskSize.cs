using System.Runtime.InteropServices;

namespace CleverGirl.Core;

public static class DiskSize
{
    public static long RoundToCluster(long logical, int cluster = 4096)
    {
        if (logical <= 0) return 0;
        return (logical + cluster - 1) / cluster * cluster;
    }

    public static long GetSizeOnDisk(string path, long logicalLength)
    {
        if (OperatingSystem.IsWindows())
        {
            // GetCompressedFileSizeW reports the compressed/sparse data size; actual
            // allocation is that rounded up to a cluster.
            long size = GetAllocatedSizeWindows(path);
            if (size >= 0) return RoundToCluster(size);
        }
        else if (OperatingSystem.IsLinux())
        {
            long size = GetAllocatedSizeLinux(path);
            if (size >= 0) return size;
        }
        return RoundToCluster(logicalLength);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string lpFileName, out uint lpFileSizeHigh);

    private const uint InvalidFileSize = 0xFFFFFFFF;

    private static long GetAllocatedSizeWindows(string path)
    {
        string extended = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : @"\\?\" + path;
        uint low = GetCompressedFileSizeW(extended, out uint high);
        if (low == InvalidFileSize && Marshal.GetLastWin32Error() != 0) return -1;
        return ((long)high << 32) | low;
    }

    // statx has a stable, arch-independent struct layout (unlike stat). stx_blocks
    // is at byte offset 48; each block is 512 bytes. Requires glibc 2.28+ / musl 1.1.24+.
    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern unsafe int Statx(int dirfd, string pathname, int flags, uint mask, byte* statxbuf);

    private const int AtFdcwd = -100;
    private const int AtSymlinkNofollow = 0x100;
    private const uint StatxBlocks = 0x0400;
    private static bool _statxBroken;

    private static unsafe long GetAllocatedSizeLinux(string path)
    {
        if (_statxBroken) return -1;
        try
        {
            byte* buf = stackalloc byte[256];
            if (Statx(AtFdcwd, path, AtSymlinkNofollow, StatxBlocks, buf) != 0) return -1;
            return *(long*)(buf + 48) * 512;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            _statxBroken = true;
            return -1;
        }
    }
}
