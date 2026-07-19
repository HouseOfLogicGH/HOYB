using CleverGirl.Core;

namespace CleverGirl.Tests;

public sealed class TempTreeFixture : IDisposable
{
    public string Root { get; }

    // Layout:
    //   root/
    //     a.bin        (10_000 bytes)
    //     sub1/
    //       b.bin      (20_000 bytes)
    //       sub2/
    //         c.bin    (30_000 bytes)
    //     empty/
    public TempTreeFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), $"clevergirl-scan-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Root);
        File.WriteAllBytes(Path.Combine(Root, "a.bin"), new byte[10_000]);
        Directory.CreateDirectory(Path.Combine(Root, "sub1"));
        File.WriteAllBytes(Path.Combine(Root, "sub1", "b.bin"), new byte[20_000]);
        Directory.CreateDirectory(Path.Combine(Root, "sub1", "sub2"));
        File.WriteAllBytes(Path.Combine(Root, "sub1", "sub2", "c.bin"), new byte[30_000]);
        Directory.CreateDirectory(Path.Combine(Root, "empty"));
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}

public class ScannerTests : IClassFixture<TempTreeFixture>
{
    private readonly TempTreeFixture _fx;
    public ScannerTests(TempTreeFixture fx) => _fx = fx;

    [Fact]
    public async Task Scan_BuildsTreeMatchingDisk()
    {
        FsNode root = await Scanner.ScanAsync(_fx.Root);

        Assert.Equal(FsNodeKind.Directory, root.Kind);
        Assert.Equal(3, root.Children.Count);

        var a = root.Children.Single(c => c.Name == "a.bin");
        Assert.Equal(FsNodeKind.File, a.Kind);
        Assert.True(a.SizeOnDisk >= 10_000);

        var sub1 = root.Children.Single(c => c.Name == "sub1");
        Assert.True(sub1.IsDirectory);
        Assert.Equal(2, sub1.Children.Count);

        var sub2 = sub1.Children.Single(c => c.Name == "sub2");
        Assert.Single(sub2.Children);
        Assert.Equal("c.bin", sub2.Children[0].Name);
        Assert.Same(sub1, sub2.Parent);

        var empty = root.Children.Single(c => c.Name == "empty");
        Assert.Empty(empty.Children);
    }

    [Fact]
    public async Task Aggregate_SumsSizesAndCountsBottomUp()
    {
        FsNode root = await Scanner.ScanAsync(_fx.Root);
        Scanner.Aggregate(root);

        var sub1 = root.Children.Single(c => c.Name == "sub1");
        var sub2 = sub1.Children.Single(c => c.Name == "sub2");
        var b = sub1.Children.Single(c => c.Name == "b.bin");

        Assert.Equal(sub2.Children[0].SizeOnDisk, sub2.TotalSize);
        Assert.Equal(b.SizeOnDisk + sub2.TotalSize, sub1.TotalSize);
        Assert.Equal(3, root.FileCount);
        Assert.Equal(root.Children.Sum(c => c.TotalSize), root.TotalSize);
        Assert.True(root.TotalSize >= 60_000);
    }

    [Fact]
    public async Task Scan_NonexistentPath_Throws()
    {
        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => Scanner.ScanAsync(Path.Combine(_fx.Root, "no-such-dir")));
    }

    [Fact]
    public async Task Scan_Cancellation_StopsEarly()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Scanner.ScanAsync(_fx.Root, ct: cts.Token));
    }

    [Fact]
    public async Task Scan_ReportsProgress()
    {
        var reports = new List<ScanProgress>();
        var progress = new SynchronousProgress(reports.Add);
        await Scanner.ScanAsync(_fx.Root, progress);

        Assert.Contains(reports, r => r.Done);
        var final = reports.Last(r => r.Done);
        Assert.Equal(3, final.Files);
        Assert.Equal(4, final.Directories); // root, sub1, sub2, empty
    }

    private sealed class SynchronousProgress : IProgress<ScanProgress>
    {
        private readonly Action<ScanProgress> _handler;
        public SynchronousProgress(Action<ScanProgress> handler) => _handler = handler;
        public void Report(ScanProgress value) => _handler(value);
    }
}
