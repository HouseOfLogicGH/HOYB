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
    public void Layout_ManyDirs_CapsAtMaxAndAggregatesRest()
    {
        var dirs = Enumerable.Range(0, 20)
            .Select(i => Dir($"d{i}", File($"f{i}", 1_000_000L * (20 - i))))
            .ToArray();
        var root = Dir("root", dirs);
        Scanner.Aggregate(root);

        var layout = LayoutEngine.Layout(root, Opts);

        var real = layout.Children.Where(c => !c.IsAggregateDirs).ToList();
        var agg = layout.Children.Where(c => c.IsAggregateDirs).ToList();
        Assert.Equal(Opts.MaxDirsPerLevel, real.Count);
        Assert.Single(agg);

        // the kept platforms are the largest dirs
        long minKept = real.Min(c => c.Node.TotalSize);
        long maxCollapsed = agg[0].CollapsedDirs.Max(d => d.TotalSize);
        Assert.True(minKept >= maxCollapsed);

        // collapsed list: the 6 smallest, sorted desc, sum matches synthetic node
        Assert.Equal(20 - Opts.MaxDirsPerLevel, agg[0].CollapsedDirs.Count);
        Assert.Equal(agg[0].CollapsedDirs.OrderByDescending(d => d.TotalSize), agg[0].CollapsedDirs);
        Assert.Equal(agg[0].CollapsedDirs.Sum(d => d.TotalSize), agg[0].Node.TotalSize);
        Assert.Equal($"+ {20 - Opts.MaxDirsPerLevel} folders", agg[0].Node.Name);

        // aggregate platform participates in the row without overlapping siblings
        foreach (var p in layout.Children)
        foreach (var q in layout.Children)
        {
            if (ReferenceEquals(p, q)) continue;
            bool sepX = Math.Abs(p.PlatformCenter.X - q.PlatformCenter.X) * 2 >= p.PlatformSize.X + q.PlatformSize.X;
            bool sepZ = Math.Abs(p.PlatformCenter.Z - q.PlatformCenter.Z) * 2 >= p.PlatformSize.Y + q.PlatformSize.Y;
            Assert.True(sepX || sepZ, $"{p.Node.Name} overlaps {q.Node.Name}");
        }
    }

    [Fact]
    public void Layout_LinearMode_BigFileMuchTallerThanSmall()
    {
        var root = Dir("root",
            File("small", 5L * 1024 * 1024 * 1024),    // 5 GB
            File("huge", 120L * 1024 * 1024 * 1024),   // 120 GB
            File("tiny", 4096));
        Scanner.Aggregate(root);

        var layout = LayoutEngine.Layout(root, Opts with { Mode = HeightMode.Linear, MaxHeight = 12f, MinHeight = 0.15f });

        float HeightOf(string name) => layout.Towers.Single(t => t.File?.Name == name).Size.Y;
        float huge = HeightOf("huge");
        float small = HeightOf("small");

        Assert.InRange(huge, 11.5f, 12.01f);            // largest ≈ full height
        Assert.True(huge / small > 10f, $"linear should make the hog tower: huge={huge}, small={small}");
    }

    [Fact]
    public void Layout_LogMode_CompressesLargeRange()
    {
        var root = Dir("root",
            File("small", 5L * 1024 * 1024 * 1024),
            File("huge", 120L * 1024 * 1024 * 1024));
        Scanner.Aggregate(root);

        var layout = LayoutEngine.Layout(root, Opts with { Mode = HeightMode.Logarithmic });

        float huge = layout.Towers.Single(t => t.File?.Name == "huge").Size.Y;
        float small = layout.Towers.Single(t => t.File?.Name == "small").Size.Y;
        Assert.True(huge / small < 2f, $"log compresses the range: huge={huge}, small={small}");
    }

    [Fact]
    public void Layout_DefaultMode_IsLinear()
    {
        Assert.Equal(HeightMode.Linear, new LayoutOptions().Mode);
    }

    [Fact]
    public void Layout_Subdirectory_HasSizePillarScaledToTotal()
    {
        // A folder whose space lives in subfolders should still show where it is:
        // each subfolder gets a pillar sized by its total.
        var root = Dir("root",
            Dir("big", File("g", 100L * 1024 * 1024 * 1024)),   // 100 GB
            Dir("small", File("s", 1024 * 1024)),               // 1 MB
            File("loose", 4096));                               // a small direct file
        Scanner.Aggregate(root);

        var layout = LayoutEngine.Layout(root, Opts with { Mode = HeightMode.Linear, MaxHeight = 12f });

        var big = layout.Children.Single(c => c.Node.Name == "big");
        var small = layout.Children.Single(c => c.Node.Name == "small");
        var bigPillar = big.Towers.Single(t => t.IsDirPillar);
        var smallPillar = small.Towers.Single(t => t.IsDirPillar);

        Assert.Equal(big.Node.TotalSize, bigPillar.SizeBytes);
        Assert.InRange(bigPillar.Size.Y, 11.5f, 12.01f);                 // biggest folder ≈ full height
        Assert.True(bigPillar.Size.Y > smallPillar.Size.Y * 10,
            $"big folder should tower: big={bigPillar.Size.Y}, small={smallPillar.Size.Y}");

        // the focus root itself gets no pillar (it represents the whole view)
        Assert.DoesNotContain(layout.Towers, t => t.IsDirPillar);
    }

    [Fact]
    public void Layout_ManyChildren_ArrangedInGridNotOneRow()
    {
        var dirs = Enumerable.Range(0, 9)
            .Select(i => Dir($"d{i}", File($"f{i}", 1_000_000)))
            .ToArray();
        var root = Dir("root", dirs);
        Scanner.Aggregate(root);

        var layout = LayoutEngine.Layout(root, Opts);

        // children should occupy multiple rows (distinct Z bands), not a single row
        int distinctRows = layout.Children
            .Select(c => MathF.Round(c.PlatformCenter.Z, 1))
            .Distinct()
            .Count();
        Assert.True(distinctRows >= 2, $"expected multiple rows, got {distinctRows}");

        // and the overall footprint should be roughly square, not massively elongated
        float minX = layout.Children.Min(c => c.PlatformCenter.X - c.PlatformSize.X / 2);
        float maxX = layout.Children.Max(c => c.PlatformCenter.X + c.PlatformSize.X / 2);
        float minZ = layout.Children.Min(c => c.PlatformCenter.Z - c.PlatformSize.Y / 2);
        float maxZ = layout.Children.Max(c => c.PlatformCenter.Z + c.PlatformSize.Y / 2);
        float aspect = (maxX - minX) / (maxZ - minZ);
        Assert.InRange(aspect, 0.25f, 4f);
    }

    [Fact]
    public void Layout_FewDirs_NoAggregatePlatform()
    {
        var root = Dir("root", Dir("a", File("f", 100)), Dir("b", File("g", 200)));
        Scanner.Aggregate(root);
        var layout = LayoutEngine.Layout(root, Opts);
        Assert.Equal(2, layout.Children.Count);
        Assert.DoesNotContain(layout.Children, c => c.IsAggregateDirs);
    }

    [Fact]
    public void Layout_DefaultDepth_IsTwo()
    {
        Assert.Equal(2, new LayoutOptions().MaxDepth);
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
