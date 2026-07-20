using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CleverGirl.Core.Mft;

/// <summary>
/// WizTree-style whole-volume scan: reads the NTFS Master File Table directly.
/// Requires Windows, an NTFS volume root, and an elevated process.
/// </summary>
public static class MftScanner
{
    public static bool IsElevated
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            return IsElevatedWindows();
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsElevatedWindows()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    public static bool IsNtfsVolumeRoot(string path)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (root is null || !string.Equals(full.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return false;
            return new DriveInfo(root).DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool ShouldUse(string rootPath) => IsNtfsVolumeRoot(rootPath) && IsElevated;

    // ---- raw volume access ----

    private const uint GenericRead = 0x80000000;
    private const uint FileShareReadWrite = 0x3;
    private const uint OpenExisting = 3;
    private const uint FsctlGetNtfsVolumeData = 0x00090064;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool DeviceIoControl(SafeHandles.SafeFileHandle handle, uint code, IntPtr inBuf, uint inSize, byte* outBuf, uint outSize, out uint returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFilePointerEx(SafeHandles.SafeFileHandle handle, long distance, out long newPointer, uint method);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool ReadFile(SafeHandles.SafeFileHandle handle, byte* buffer, uint toRead, out uint read, IntPtr overlapped);

    private static class SafeHandles
    {
        public sealed class SafeFileHandle : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
        {
            public SafeFileHandle() : base(true) { }
            protected override bool ReleaseHandle() => CloseHandle(handle);
            [DllImport("kernel32.dll")]
            private static extern bool CloseHandle(IntPtr h);
        }
    }

    private readonly record struct VolumeData(int BytesPerCluster, int BytesPerRecord, long MftValidDataLength, long MftStartLcn);

    /// <summary>Reads the whole MFT, parses it, and attaches the resulting tree under <paramref name="root"/>.</summary>
    public static unsafe void ScanInto(FsNode root, string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        string drive = Path.GetPathRoot(Path.GetFullPath(rootPath))!.TrimEnd('\\'); // "C:"
        using var volume = CreateFileW($@"\\.\{drive}", GenericRead, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (volume.IsInvalid)
            throw new IOException($"Cannot open volume {drive} (error {Marshal.GetLastWin32Error()})");

        // NTFS_VOLUME_DATA_BUFFER: five LARGE_INTEGERs (serial, sectors, total/free
        // clusters, reserved) land BytesPerSector @40, BytesPerCluster @44,
        // BytesPerFileRecordSegment @48, then MftValidDataLength @56, MftStartLcn @64
        byte* vd = stackalloc byte[128];
        if (!DeviceIoControl(volume, FsctlGetNtfsVolumeData, IntPtr.Zero, 0, vd, 128, out _, IntPtr.Zero))
            throw new IOException($"FSCTL_GET_NTFS_VOLUME_DATA failed (error {Marshal.GetLastWin32Error()})");
        var vol = new VolumeData(
            BytesPerCluster: *(int*)(vd + 44),
            BytesPerRecord: *(int*)(vd + 48),
            MftValidDataLength: *(long*)(vd + 56),
            MftStartLcn: *(long*)(vd + 64));
        if (vol.BytesPerCluster <= 0 || vol.BytesPerRecord <= 0)
            throw new IOException("Implausible NTFS volume geometry");

        // record 0 = $MFT itself; its $DATA runlist locates every MFT extent
        byte[] mftRecord = ReadAt(volume, vol.MftStartLcn * vol.BytesPerCluster, vol.BytesPerRecord);
        if (!MftParser.ApplyFixups(mftRecord, 512))
            throw new IOException("$MFT record failed fixup validation");
        var extents = ExtractDataRunList(mftRecord);
        if (extents.Count == 0)
            throw new IOException("$MFT has no data extents");

        long totalRecords = vol.MftValidDataLength / vol.BytesPerRecord;
        var entries = new Dictionary<long, MftEntry>((int)Math.Min(totalRecords, 4_000_000));
        var pendingExtensions = new List<MftEntry>();

        long recordIndex = 0;
        int files = 0, dirs = 1;
        long bytes = 0;
        const int chunkClusters = 512; // read in ~2 MB chunks at 4 KB clusters

        foreach (var (lcn, clusters) in extents)
        {
            long clustersDone = 0;
            while (clustersDone < clusters && recordIndex < totalRecords)
            {
                ct.ThrowIfCancellationRequested();
                long readClusters = Math.Min(chunkClusters, clusters - clustersDone);
                byte[] chunk = ReadAt(volume, (lcn + clustersDone) * vol.BytesPerCluster, (int)(readClusters * vol.BytesPerCluster));

                for (int off = 0; off + vol.BytesPerRecord <= chunk.Length && recordIndex < totalRecords; off += vol.BytesPerRecord, recordIndex++)
                {
                    var record = chunk.AsSpan(off, vol.BytesPerRecord);
                    if (!MftParser.ApplyFixups(record, 512)) continue;
                    if (!MftParser.TryParseRecord(record, recordIndex, out var entry)) continue;
                    if (!entry.InUse) continue;

                    if (entry.BaseIndex != 0)
                    {
                        pendingExtensions.Add(entry);
                    }
                    else
                    {
                        entries[entry.Index] = entry;
                        if (entry.Name is not null)
                        {
                            if (entry.IsDirectory) dirs++;
                            else { files++; bytes += entry.AllocatedSize; }
                        }
                    }

                    if (recordIndex % 100_000 == 0)
                        progress?.Report(new ScanProgress(dirs, files, bytes, $"MFT record {recordIndex:N0} / {totalRecords:N0}", Done: false, Note: null));
                }
                clustersDone += readClusters;
            }
        }

        // fold extension records into their base entries
        foreach (var ext in pendingExtensions)
        {
            if (!entries.TryGetValue(ext.BaseIndex, out var baseEntry)) continue;
            entries[ext.BaseIndex] = baseEntry with
            {
                AllocatedSize = baseEntry.AllocatedSize + ext.AllocatedSize,
                Name = baseEntry.Name ?? ext.Name,
                ParentIndex = baseEntry.Name is null && ext.Name is not null ? ext.ParentIndex : baseEntry.ParentIndex,
            };
        }

        var assembled = MftTreeBuilder.AssembleTree(root.FullPath, entries);
        lock (Scanner.TreeLock)
        {
            root.Children.Clear();
            foreach (var child in assembled.Children)
            {
                child.Parent = root;
                root.Children.Add(child);
            }
        }
        progress?.Report(new ScanProgress(dirs, files, bytes, root.FullPath, Done: true, Note: "MFT"));
    }

    private static List<(long Lcn, long Clusters)> ExtractDataRunList(ReadOnlySpan<byte> record)
    {
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(record[0x14..]);
        while (offset + 8 <= record.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(record[offset..]);
            if (type == 0xFFFFFFFF) break;
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(record[(offset + 4)..]);
            if (length <= 0 || offset + length > record.Length) break;
            if (type == 0x80 && record[offset + 8] != 0) // non-resident $DATA
            {
                int runOffset = BinaryPrimitives.ReadUInt16LittleEndian(record[(offset + 0x20)..]);
                return MftParser.ParseRunList(record.Slice(offset + runOffset, length - runOffset));
            }
            offset += length;
        }
        return new List<(long, long)>();
    }

    private static unsafe byte[] ReadAt(SafeHandles.SafeFileHandle volume, long position, int count)
    {
        if (!SetFilePointerEx(volume, position, out _, 0 /* FILE_BEGIN */))
            throw new IOException($"Seek to {position} failed (error {Marshal.GetLastWin32Error()})");
        var buffer = new byte[count];
        fixed (byte* p = buffer)
        {
            if (!ReadFile(volume, p, (uint)count, out uint read, IntPtr.Zero) || read != count)
                throw new IOException($"Read of {count} bytes at {position} failed (error {Marshal.GetLastWin32Error()})");
        }
        return buffer;
    }
}
