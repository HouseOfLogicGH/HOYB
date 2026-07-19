using System.Numerics;
using CleverGirl.Core;

namespace CleverGirl.Tests;

public class LayoutTests
{
    private static readonly LayoutOptions Opts = new();

    private static FsNode Dir(string name, params FsNode[] children)
    {
        var d = new FsNode { Name = name, FullPath = "/" + name, Kind = FsNodeKind.Directory };
        foreach (var c in children) { c.Parent = d; d.Children.Add(c); }
        return d;
    }

    private static FsNode File(string name, long size) =>
        new() { Name = name, FullPath = "/" + name, Kind = FsNodeKind.File, SizeOnDisk = size };

    [Fact]
    public void TowerHeight_MonotoneAndAboveMinimum()
    {
        long[] sizes = [0, 1, 1024, 1 << 20, 1L << 30, 1L << 40];
        float prev = -1;
        foreach (long s in sizes)
        {
            float h = LayoutEngine.TowerHeight(s, Opts);
            Assert.True(h >= Opts.MinHeight, $"height {h} below minimum for size {s}");
            Assert.True(h >= prev, $"height not monotone at size {s}");
            prev = h;
        }
    }

    [Fact]
    public void Layout_SiblingPlatforms_DoNotOverlap()
    {
        var root = Dir("root",
            Dir("a", File("a1", 5_000_000), File("a2", 1_000)),
            Dir("b", Enumerable.Range(0, 40).Select(i => File($"b{i}", 10_000 * (i + 1))).ToArray()),
            Dir("c", File("c1", 123)));
        Scanner.Aggregate(root);

        var layout = LayoutEngine.Layout(root, Opts);
        Assert.Equal(3, layout.Children.Count);

        for (int i = 0; i < layout.Children.Count; i++)
        for (int j = i + 1; j < layout.Children.Count; j++)
        {
            var p = layout.Children[i];
            var q = layout.Children[j];
            bool sepX = Math.Abs(p.PlatformCenter.X - q.PlatformCenter.X) * 2 >= p.PlatformSize.X + q.PlatformSize.X;
            bool sepZ = Math.Abs(p.PlatformCenter.Z - q.PlatformCenter.Z) * 2 >= p.PlatformSize.Y + q.PlatformSize.Y;
            Assert.True(sepX || sepZ, $"platforms {p.Node.Name} and {q.Node.Name} overlap");
        }
    }

    [Fact]
    public void Layout_TowersStayWithinTheirPlatform()
    {
        var root = Dir("root", Enumerable.Range(0, 25).Select(i => File($"f{i}", 1000L << (i % 12))).ToArray());
        Scanner.Aggregate(root);

        var layout = LayoutEngine.Layout(root, Opts);
        foreach (var t in layout.Towers)
        {
            Assert.True(t.Center.X - t.Size.X / 2 >= layout.PlatformCenter.X - layout.PlatformSize.X / 2 - 1e-3);
            Assert.True(t.Center.X + t.Size.X / 2 <= layout.PlatformCenter.X + layout.PlatformSize.X / 2 + 1e-3);
            Assert.True(t.Center.Z - t.Size.Z / 2 >= layout.PlatformCenter.Z - layout.PlatformSize.Y / 2 - 1e-3);
            Assert.True(t.Center.Z + t.Size.Z / 2 <= layout.PlatformCenter.Z + layout.PlatformSize.Y / 2 + 1e-3);
        }
    }

    [Fact]
    public void Layout_TopNSelection_KeepsLargestAndAggregatesRest()
    {
        int n = Opts.MaxTowersPerPlatform;
        var files = Enumerable.Range(0, n + 10).Select(i => File($"f{i}", 1000L * (i + 1))).ToArray();
        var root = Dir("root", files);
        Scanner.Aggregate(root);

        var layout = LayoutEngine.Layout(root, Opts);

        var real = layout.Towers.Where(t => !t.IsAggregate).ToList();
        var agg = layout.Towers.Where(t => t.IsAggregate).ToList();
        Assert.Equal(n, real.Count);
        Assert.Single(agg);

        // the kept towers are exactly the n largest files
        long minKept = real.Min(t => t.File!.SizeOnDisk);
        long expectedMinKept = files.OrderByDescending(f => f.SizeOnDisk).Take(n).Min(f => f.SizeOnDisk);
        Assert.Equal(expectedMinKept, minKept);

        // aggregate holds the remainder sum: files 1000..10_000
        long remainder = files.OrderByDescending(f => f.SizeOnDisk).Skip(n).Sum(f => f.SizeOnDisk);
        Assert.Equal(remainder, agg[0].SizeBytes);
    }

    [Fact]
    public void Layout_DepthCutoff_MarksUnexpandedChildren()
    {
        var deep = Dir("d1", Dir("d2", Dir("d3", Dir("d4", File("leaf", 42)))));
        var root = Dir("root", deep);
        Scanner.Aggregate(root);

        var layout = LayoutEngine.Layout(root, Opts with { MaxDepth = 2 });

        var d1 = layout.Children.Single();
        var d2 = d1.Children.Single();
        Assert.Empty(d2.Children);
        Assert.True(d2.HasUnexpandedChildren);
        Assert.False(d1.HasUnexpandedChildren);
    }
}

public class RayMathTests
{
    [Fact]
    public void RayAabb_HitFromOutside()
    {
        bool hit = RayMath.RayAabb(new Vector3(0, 0, -10), Vector3.UnitZ,
            new Vector3(-1, -1, -1), new Vector3(1, 1, 1), out float t);
        Assert.True(hit);
        Assert.Equal(9f, t, 3);
    }

    [Fact]
    public void RayAabb_Miss()
    {
        bool hit = RayMath.RayAabb(new Vector3(5, 5, -10), Vector3.UnitZ,
            new Vector3(-1, -1, -1), new Vector3(1, 1, 1), out _);
        Assert.False(hit);
    }

    [Fact]
    public void RayAabb_OriginInsideBox_Hits()
    {
        bool hit = RayMath.RayAabb(Vector3.Zero, Vector3.UnitX,
            new Vector3(-1, -1, -1), new Vector3(1, 1, 1), out float t);
        Assert.True(hit);
        Assert.True(t >= 0);
    }

    [Fact]
    public void RayAabb_BoxBehindRay_Misses()
    {
        bool hit = RayMath.RayAabb(new Vector3(0, 0, 10), Vector3.UnitZ,
            new Vector3(-1, -1, -1), new Vector3(1, 1, 1), out _);
        Assert.False(hit);
    }
}
