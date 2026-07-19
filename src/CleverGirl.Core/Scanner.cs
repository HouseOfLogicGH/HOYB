using System.Collections.Concurrent;
using System.Diagnostics;

namespace CleverGirl.Core;

public sealed record ScanProgress(int Directories, int Files, long Bytes, string CurrentPath, bool Done, string? Note = null);

public sealed class ScanSession
{
    public required FsNode Root { get; init; }
    public required Task Completion { get; init; }
}

public static class Scanner
{
    /// <summary>
    /// Guards tree mutation. The scanner takes it once per directory to attach children;
    /// consumers take it while reading the tree (aggregate + scene rebuild) mid-scan.
    /// </summary>
    public static object TreeLock { get; } = new();

    public static Task<FsNode> ScanAsync(string rootPath, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
        => Task.Run(() =>
        {
            var session = Start(rootPath, progress, ct);
            session.Completion.GetAwaiter().GetResult();
            return session.Root;
        }, ct);

    /// <summary>
    /// Starts a scan and returns immediately; <see cref="ScanSession.Root"/> grows while the
    /// scan runs (read it under <see cref="TreeLock"/> until <see cref="ScanSession.Completion"/> finishes).
    /// </summary>
    public static ScanSession Start(string rootPath, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        var rootInfo = new DirectoryInfo(rootPath);
        if (!rootInfo.Exists) throw new DirectoryNotFoundException($"Directory not found: {rootPath}");
        ct.ThrowIfCancellationRequested();

        var root = new FsNode { Name = rootInfo.Name, FullPath = rootInfo.FullName, Kind = FsNodeKind.Directory };
        var completion = Task.Run(() =>
        {
            if (Mft.MftScanner.ShouldUse(rootPath))
            {
                try
                {
                    Mft.MftScanner.ScanInto(root, rootPath, progress, ct);
                    return;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    progress?.Report(new ScanProgress(0, 0, 0, rootPath, Done: false,
                        Note: $"MFT scan failed ({e.Message}) — falling back to directory walk"));
                    lock (TreeLock) root.Children.Clear();
                }
            }
            Scan(root, progress, ct);
        }, ct);
        return new ScanSession { Root = root, Completion = completion };
    }

    private static void Scan(FsNode root, IProgress<ScanProgress>? progress, CancellationToken ct)
    {

        var queue = new ConcurrentQueue<FsNode>();
        queue.Enqueue(root);
        int pending = 1;
        int directories = 1, files = 0;
        long bytes = 0;
        string currentPath = root.FullPath;

        var reportTimer = Stopwatch.StartNew();
        long lastReportMs = 0;

        void MaybeReport()
        {
            long now = reportTimer.ElapsedMilliseconds;
            long last = Interlocked.Read(ref lastReportMs);
            if (now - last >= 200 && Interlocked.CompareExchange(ref lastReportMs, now, last) == last)
                progress?.Report(new ScanProgress(directories, files, Interlocked.Read(ref bytes), currentPath, Done: false));
        }

        void ProcessDirectory(FsNode dir)
        {
            currentPath = dir.FullPath;
            var local = new List<FsNode>();
            try
            {
                foreach (var info in new DirectoryInfo(dir.FullPath).EnumerateFileSystemInfos())
                {
                    ct.ThrowIfCancellationRequested();
                    bool isReparse = (info.Attributes & FileAttributes.ReparsePoint) != 0;
                    if (info is DirectoryInfo)
                    {
                        local.Add(new FsNode
                        {
                            Name = info.Name,
                            FullPath = info.FullName,
                            Kind = isReparse ? FsNodeKind.Symlink : FsNodeKind.Directory,
                            Parent = dir,
                        });
                    }
                    else if (info is FileInfo fi)
                    {
                        long size = isReparse ? 0 : DiskSize.GetSizeOnDisk(fi.FullName, fi.Length);
                        local.Add(new FsNode
                        {
                            Name = info.Name,
                            FullPath = info.FullName,
                            Kind = isReparse ? FsNodeKind.Symlink : FsNodeKind.File,
                            Parent = dir,
                            SizeOnDisk = size,
                        });
                        Interlocked.Increment(ref files);
                        Interlocked.Add(ref bytes, size);
                    }
                }
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                dir.AccessDenied = true;
            }

            lock (TreeLock)
            {
                dir.Children.AddRange(local);
            }

            // Enqueue (and count) children before the caller decrements this directory's
            // pending slot, so workers never see an empty queue with pending == 0 early.
            foreach (var child in local)
            {
                if (child.Kind == FsNodeKind.Directory)
                {
                    Interlocked.Increment(ref pending);
                    Interlocked.Increment(ref directories);
                    queue.Enqueue(child);
                }
            }
            MaybeReport();
        }

        int workerCount = Math.Clamp(Environment.ProcessorCount, 2, 16);
        var workers = new Task[workerCount];
        for (int i = 0; i < workerCount; i++)
        {
            workers[i] = Task.Run(() =>
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (queue.TryDequeue(out var dir))
                    {
                        ProcessDirectory(dir);
                        Interlocked.Decrement(ref pending);
                    }
                    else if (Volatile.Read(ref pending) == 0)
                    {
                        break;
                    }
                    else
                    {
                        Thread.Yield();
                    }
                }
            }, ct);
        }

        Task.WhenAll(workers).GetAwaiter().GetResult();
        progress?.Report(new ScanProgress(directories, files, bytes, root.FullPath, Done: true));
    }

    /// <summary>Post-order fill of TotalSize and FileCount. Call under <see cref="TreeLock"/> if the scan is still running.</summary>
    public static void Aggregate(FsNode root)
    {
        var order = new List<FsNode>();
        var stack = new Stack<FsNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            order.Add(n);
            foreach (var c in n.Children) stack.Push(c);
        }

        for (int i = order.Count - 1; i >= 0; i--)
        {
            var n = order[i];
            if (n.IsDirectory)
            {
                long total = 0;
                int count = 0;
                foreach (var c in n.Children)
                {
                    total += c.TotalSize;
                    count += c.FileCount;
                }
                n.TotalSize = total;
                n.FileCount = count;
            }
            else
            {
                n.TotalSize = n.SizeOnDisk;
                n.FileCount = 1;
            }
        }
    }
}
