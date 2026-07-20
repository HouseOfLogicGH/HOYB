using System.Numerics;

namespace CleverGirl.Core;

/// <summary>
/// A box standing on a platform. Null File + IsAggregate = the "everything else" file tower.
/// IsDirPillar = a marker sized by the whole folder's total, so directory space is visible.
/// </summary>
public readonly record struct TowerInstance(FsNode? File, Vector3 Center, Vector3 Size, bool IsAggregate, long SizeBytes, bool IsDirPillar = false);

public sealed class LayoutNode
{
    public required FsNode Node { get; init; }

    /// <summary>Center of the platform in XZ; Y = 0 is the platform's top surface.</summary>
    public Vector3 PlatformCenter;

    /// <summary>X = width, Y = depth (along world Z).</summary>
    public Vector2 PlatformSize;

    public List<TowerInstance> Towers { get; } = new();
    public LayoutNode? Parent;
    public List<LayoutNode> Children { get; } = new();

    /// <summary>True when subdirectories exist but lie beyond MaxDepth (double-click to expand).</summary>
    public bool HasUnexpandedChildren;

    /// <summary>This platform stands in for the folders that didn't make the per-level cap.</summary>
    public bool IsAggregateDirs;

    /// <summary>Only set when <see cref="IsAggregateDirs"/>; sorted by size descending.</summary>
    public List<FsNode> CollapsedDirs { get; } = new();
}

/// <summary>How a tower's size on disk maps to its height.</summary>
public enum HeightMode
{
    /// <summary>Height proportional to size; the biggest tower in view reaches MaxHeight. Hogs visibly dominate.</summary>
    Linear,
    /// <summary>Height proportional to log2(size); tiny files stay visible but large sizes compress together.</summary>
    Logarithmic,
}

public sealed record LayoutOptions(
    int MaxDepth = 2,
    int MaxTowersPerPlatform = 64,
    int MaxDirsPerLevel = 14,
    float CellSize = 1.2f,
    float GapX = 3f,
    float GapZ = 8f,
    float MinHeight = 0.15f,
    float HeightPerLog2 = 0.35f,
    HeightMode Mode = HeightMode.Linear,
    float MaxHeight = 14f);

public static class LayoutEngine
{
    public const float TowerBase = 0.9f;
    public const float PillarBase = 1.6f;      // directory size pillars are chunkier than file towers
    public const float PillarReserve = 2.6f;   // front strip reserved on a platform for its pillar
    public const float PlatformMargin = 0.8f;
    public const float MinPlatformSide = 2.5f;
    public const float PlatformThickness = 0.3f;

    /// <summary>Logarithmic single-tower height (used by <see cref="HeightMode.Logarithmic"/>).</summary>
    public static float TowerHeight(long sizeOnDisk, LayoutOptions o)
    {
        if (sizeOnDisk <= 0) return o.MinHeight;
        return o.MinHeight + o.HeightPerLog2 * (float)Math.Log2(1 + sizeOnDisk / 1024.0);
    }

    /// <summary>Size mapped to [0,1] against a reference (the largest tower in view), per height mode. Shared by height and colour.</summary>
    public static float NormalizedSize(long size, long reference, HeightMode mode)
    {
        if (size <= 0 || reference <= 0) return 0f;
        if (mode == HeightMode.Linear)
            return Math.Clamp((float)((double)size / reference), 0f, 1f);
        double s = Math.Log2(1 + size / 1024.0);
        double r = Math.Log2(1 + reference / 1024.0);
        return r <= 0 ? 0f : (float)Math.Clamp(s / r, 0.0, 1.0);
    }

    /// <summary>Children fan out toward +Z from the focus root, which is centered at the origin.</summary>
    public static LayoutNode Layout(FsNode focusRoot, LayoutOptions o)
    {
        var root = BuildSkeleton(focusRoot, o, depth: 0);
        Position(root, o, centerX: 0, frontZ: -root.Ln.PlatformSize.Y / 2);

        // Linear heights need the largest tower across the whole view as the reference.
        if (o.Mode == HeightMode.Linear)
        {
            long reference = 1;
            MaxTowerBytes(root.Ln, ref reference);
            ApplyLinearHeights(root.Ln, reference, o);
        }
        return root.Ln;
    }

    private static void MaxTowerBytes(LayoutNode ln, ref long max)
    {
        foreach (var t in ln.Towers)
            if (t.SizeBytes > max) max = t.SizeBytes;
        foreach (var c in ln.Children)
            MaxTowerBytes(c, ref max);
    }

    private static void ApplyLinearHeights(LayoutNode ln, long reference, LayoutOptions o)
    {
        for (int i = 0; i < ln.Towers.Count; i++)
        {
            var t = ln.Towers[i];
            float p = NormalizedSize(t.SizeBytes, reference, HeightMode.Linear);
            float h = o.MinHeight + p * (o.MaxHeight - o.MinHeight);
            var c = t.Center;
            float bse = t.IsDirPillar ? PillarBase : TowerBase;
            ln.Towers[i] = t with { Center = new Vector3(c.X, h / 2f, c.Z), Size = new Vector3(bse, h, bse) };
        }
        foreach (var child in ln.Children)
            ApplyLinearHeights(child, reference, o);
    }

    private sealed class Pending
    {
        public required LayoutNode Ln;
        public float SubtreeWidth;   // X extent of this node's platform + all descendants
        public float SubtreeDepth;   // Z extent of the same
        public float RelX;           // X of this child's center, relative to the parent node's center
        public float RelFrontZ;      // front Z of this child's subtree, relative to the children-block front
        public List<TowerInstance> TowerOffsets = new();
        public List<Pending> Children = new();
    }

    private static Pending BuildSkeleton(FsNode node, LayoutOptions o, int depth)
    {
        var ln = new LayoutNode { Node = node };
        var pending = new Pending { Ln = ln };

        // Towers: every non-directory child; top N by size, the rest collapse into one aggregate.
        var fileChildren = node.Children.Where(c => !c.IsDirectory)
                                        .OrderByDescending(c => c.SizeOnDisk)
                                        .ToList();
        var kept = fileChildren.Take(o.MaxTowersPerPlatform).ToList();
        long remainder = 0;
        for (int i = o.MaxTowersPerPlatform; i < fileChildren.Count; i++)
            remainder += fileChildren[i].SizeOnDisk;
        bool hasAggregate = fileChildren.Count > o.MaxTowersPerPlatform;

        int towerCount = kept.Count + (hasAggregate ? 1 : 0);
        int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(towerCount)));
        int rows = Math.Max(1, (int)Math.Ceiling(towerCount / (double)cols));

        // Every subdirectory (but not the focus root) gets a size pillar at the front of its
        // platform, so folders whose space lives in sub-subfolders are still visible at a glance.
        bool wantPillar = depth > 0 && node.TotalSize > 0;
        float pillarReserve = wantPillar ? PillarReserve : 0f;

        float width = Math.Max(MinPlatformSide, cols * o.CellSize + 2 * PlatformMargin);
        float depthZ = Math.Max(MinPlatformSide, rows * o.CellSize + 2 * PlatformMargin) + pillarReserve;
        ln.PlatformSize = new Vector2(width, depthZ);

        float gridShift = pillarReserve / 2f; // push the file grid back to clear the front strip
        for (int i = 0; i < towerCount; i++)
        {
            int ci = i % cols, ri = i / cols;
            float x = (ci - (cols - 1) / 2f) * o.CellSize;
            float z = (ri - (rows - 1) / 2f) * o.CellSize + gridShift;
            bool isAgg = hasAggregate && i == towerCount - 1;
            FsNode? file = isAgg ? null : kept[i];
            long bytes = isAgg ? remainder : file!.SizeOnDisk;
            float h = TowerHeight(bytes, o);
            pending.TowerOffsets.Add(new TowerInstance(file, new Vector3(x, h / 2, z), new Vector3(TowerBase, h, TowerBase), isAgg, bytes));
        }

        if (wantPillar)
        {
            float pillarZ = -depthZ / 2f + pillarReserve / 2f; // centered in the reserved front strip
            float ph = TowerHeight(node.TotalSize, o);         // provisional; linear pass rescales
            pending.TowerOffsets.Add(new TowerInstance(
                File: null,
                Center: new Vector3(0, ph / 2f, pillarZ),
                Size: new Vector3(PillarBase, ph, PillarBase),
                IsAggregate: false,
                SizeBytes: node.TotalSize,
                IsDirPillar: true));
        }

        // Subdirectories
        var dirChildren = node.Children.Where(c => c.IsDirectory).OrderByDescending(c => c.TotalSize).ToList();
        if (dirChildren.Count > 0 && depth < o.MaxDepth)
        {
            var keptDirs = dirChildren.Take(o.MaxDirsPerLevel).ToList();
            var collapsed = dirChildren.Skip(o.MaxDirsPerLevel).ToList();

            foreach (var dc in keptDirs)
            {
                var child = BuildSkeleton(dc, o, depth + 1);
                child.Ln.Parent = ln;
                ln.Children.Add(child.Ln);
                pending.Children.Add(child);
            }

            if (collapsed.Count > 0)
            {
                var aggNode = new FsNode
                {
                    Name = $"+ {collapsed.Count} folders",
                    FullPath = node.FullPath + "::collapsed",
                    Kind = FsNodeKind.Directory,
                };
                aggNode.TotalSize = collapsed.Sum(d => d.TotalSize);
                aggNode.FileCount = collapsed.Sum(d => d.FileCount);

                var aggLn = new LayoutNode { Node = aggNode, PlatformSize = new Vector2(3.5f, 3f) };
                aggLn.IsAggregateDirs = true;
                aggLn.CollapsedDirs.AddRange(collapsed);
                aggLn.Parent = ln;
                ln.Children.Add(aggLn);
                var aggPending = new Pending
                {
                    Ln = aggLn,
                    SubtreeWidth = aggLn.PlatformSize.X,
                    SubtreeDepth = aggLn.PlatformSize.Y,
                };
                // pillar for the combined size of all collapsed folders
                float aggH = TowerHeight(aggNode.TotalSize, o);
                aggPending.TowerOffsets.Add(new TowerInstance(
                    File: null, Center: new Vector3(0, aggH / 2f, 0),
                    Size: new Vector3(PillarBase, aggH, PillarBase),
                    IsAggregate: false, SizeBytes: aggNode.TotalSize, IsDirPillar: true));
                pending.Children.Add(aggPending);
            }
        }
        else if (dirChildren.Count > 0)
        {
            ln.HasUnexpandedChildren = true;
        }

        ArrangeChildren(pending, o);
        return pending;
    }

    /// <summary>
    /// Packs a node's children into a roughly square grid of rows sitting behind the
    /// platform (instead of one long row), and records the node's own subtree extents.
    /// </summary>
    private static void ArrangeChildren(Pending pending, LayoutOptions o)
    {
        float platformW = pending.Ln.PlatformSize.X;
        float platformD = pending.Ln.PlatformSize.Y;

        var kids = pending.Children;
        if (kids.Count == 0)
        {
            pending.SubtreeWidth = platformW;
            pending.SubtreeDepth = platformD;
            return;
        }

        int n = kids.Count;
        int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(n)));
        int rows = (int)Math.Ceiling(n / (double)cols);

        var rowWidth = new float[rows];
        var rowDepth = new float[rows];
        float blockWidth = 0;
        for (int r = 0; r < rows; r++)
        {
            float w = 0, d = 0;
            int count = 0;
            for (int c = 0; c < cols; c++)
            {
                int idx = r * cols + c;
                if (idx >= n) break;
                w += kids[idx].SubtreeWidth;
                d = Math.Max(d, kids[idx].SubtreeDepth);
                count++;
            }
            if (count > 0) w += o.GapX * (count - 1);
            rowWidth[r] = w;
            rowDepth[r] = d;
            blockWidth = Math.Max(blockWidth, w);
        }
        float blockDepth = rowDepth.Sum() + o.GapZ * (rows - 1);

        float rowFrontZ = 0;
        for (int r = 0; r < rows; r++)
        {
            float cursor = -rowWidth[r] / 2f; // center each row on the parent's X
            for (int c = 0; c < cols; c++)
            {
                int idx = r * cols + c;
                if (idx >= n) break;
                var kid = kids[idx];
                kid.RelX = cursor + kid.SubtreeWidth / 2f;
                kid.RelFrontZ = rowFrontZ;
                cursor += kid.SubtreeWidth + o.GapX;
            }
            rowFrontZ += rowDepth[r] + o.GapZ;
        }

        pending.SubtreeWidth = Math.Max(platformW, blockWidth);
        pending.SubtreeDepth = platformD + o.GapZ + blockDepth;
    }

    private static void Position(Pending pending, LayoutOptions o, float centerX, float frontZ)
    {
        var ln = pending.Ln;
        float pz = frontZ + ln.PlatformSize.Y / 2;
        ln.PlatformCenter = new Vector3(centerX, 0, pz);

        foreach (var tower in pending.TowerOffsets)
            ln.Towers.Add(tower with { Center = ln.PlatformCenter + tower.Center });

        if (pending.Children.Count == 0) return;

        float childBlockFrontZ = frontZ + ln.PlatformSize.Y + o.GapZ;
        foreach (var child in pending.Children)
            Position(child, o, centerX + child.RelX, childBlockFrontZ + child.RelFrontZ);
    }
}
