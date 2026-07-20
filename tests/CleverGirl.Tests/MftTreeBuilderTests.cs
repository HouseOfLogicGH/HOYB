using CleverGirl.Core;
using CleverGirl.Core.Mft;

namespace CleverGirl.Tests;

public class MftTreeBuilderTests
{
    private static MftEntry Dir(long index, long parent, string name) =>
        new(index, InUse: true, IsDirectory: true, parent, name, 0, 0);

    private static MftEntry File(long index, long parent, string name, long size) =>
        new(index, InUse: true, IsDirectory: false, parent, name, size, 0);

    private static Dictionary<long, MftEntry> Map(params MftEntry[] entries) =>
        entries.ToDictionary(e => e.Index);

    [Fact]
    public void Assemble_NestedTree_PathsAndSizes()
    {
        var root = MftTreeBuilder.AssembleTree(@"C:\", Map(
            Dir(5, 5, "."),
            Dir(100, 5, "Users"),
            Dir(101, 100, "flood"),
            File(102, 101, "notes.txt", 4096),
            File(103, 5, "pagefile.sys", 1 << 20)));

        Assert.Equal(@"C:\", root.FullPath);
        Assert.Equal(2, root.Children.Count);

        var users = root.Children.Single(c => c.Name == "Users");
        var flood = users.Children.Single();
        Assert.Equal(Path.Combine(@"C:\", "Users", "flood"), flood.FullPath);
        var notes = flood.Children.Single();
        Assert.Equal(4096, notes.SizeOnDisk);
        Assert.Same(flood, notes.Parent);
    }

    [Fact]
    public void Assemble_OrphanAndNotInUse_Dropped()
    {
        var root = MftTreeBuilder.AssembleTree(@"C:\", Map(
            Dir(5, 5, "."),
            File(100, 999, "orphan.txt", 100),
            new MftEntry(101, InUse: false, IsDirectory: false, 5, "deleted.txt", 100, 0)));

        Assert.Empty(root.Children);
    }

    [Fact]
    public void Assemble_Metafiles_Dropped_ButRecycleBinKept()
    {
        var root = MftTreeBuilder.AssembleTree(@"C:\", Map(
            Dir(5, 5, "."),
            File(0, 5, "$MFT", 1 << 28),                 // low-index metafile
            File(200, 5, "$SomeMeta", 100),              // $-prefixed at root
            Dir(201, 5, "$RECYCLE.BIN"),                 // exception: keep
            File(202, 201, "trashed.bin", 500)));

        Assert.Single(root.Children);
        var bin = root.Children.Single();
        Assert.Equal("$RECYCLE.BIN", bin.Name);
        Assert.Single(bin.Children);
    }

    [Fact]
    public void Assemble_SelfParentBelowRoot_DoesNotLoop()
    {
        var root = MftTreeBuilder.AssembleTree(@"C:\", Map(
            Dir(5, 5, "."),
            Dir(100, 100, "loopy"),
            File(101, 100, "inside.txt", 10)));

        // "loopy" parents itself → unreachable from root → dropped
        Assert.Empty(root.Children);
    }

    [Fact]
    public void Assemble_AggregateWorksOnResult()
    {
        var root = MftTreeBuilder.AssembleTree(@"C:\", Map(
            Dir(5, 5, "."),
            Dir(100, 5, "data"),
            File(101, 100, "a.bin", 1000),
            File(102, 100, "b.bin", 2000)));

        Scanner.Aggregate(root);
        Assert.Equal(3000, root.TotalSize);
        Assert.Equal(2, root.FileCount);
    }
}
