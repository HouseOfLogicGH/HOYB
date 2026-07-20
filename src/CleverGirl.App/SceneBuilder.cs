using System.Numerics;
using CleverGirl.Core;

namespace CleverGirl.App;

public static class SceneBuilder
{
    private static readonly Vector4 PlatformColor = new(0.10f, 0.16f, 0.22f, 1f);
    private static readonly Vector4 PlatformDenied = new(0.42f, 0.08f, 0.08f, 1f);
    private static readonly Vector4 AggregateColor = new(0.40f, 0.42f, 0.48f, 1f);
    private static readonly Vector4 AggregateDirsColor = new(0.16f, 0.18f, 0.22f, 1f);
    private static readonly Vector4 SymlinkColor = new(0.15f, 0.85f, 0.30f, 1f);
    private static readonly Vector4 WireColor = new(0.10f, 0.65f, 0.75f, 1f);

    public static Scene Build(FsNode focusRoot, LayoutOptions options)
    {
        var root = LayoutEngine.Layout(focusRoot, options);

        // scene-wide reference (largest tower, incl. aggregates) drives the colour ramp,
        // matching how linear/log height is normalised so colour and height agree.
        long reference = 1;
        FsNode? largestFile = null;
        Walk(root, ln =>
        {
            foreach (var t in ln.Towers)
            {
                if (t.SizeBytes > reference) reference = t.SizeBytes;
                if (t.File is { } f && f.Kind == FsNodeKind.File && f.SizeOnDisk >= (largestFile?.SizeOnDisk ?? 0))
                    largestFile = f;
            }
        });

        var boxes = new List<BoxInstance>();
        var wires = new List<(Vector3, Vector3, Vector4)>();
        var picks = new List<PickTarget>();
        var labels = new List<LabelInfo>();

        Walk(root, ln =>
        {
            var pc = ln.PlatformCenter;
            var ps = ln.PlatformSize;

            var platformBox = new BoxInstance(
                pc + new Vector3(0, -LayoutEngine.PlatformThickness / 2, 0),
                new Vector3(ps.X, LayoutEngine.PlatformThickness, ps.Y),
                ln.IsAggregateDirs ? AggregateDirsColor : ln.Node.AccessDenied ? PlatformDenied : PlatformColor,
                ln.IsAggregateDirs ? 0.15f : ln.Node.AccessDenied ? 0.5f : 0.3f);
            picks.Add(new PickTarget(
                new Vector3(pc.X - ps.X / 2, pc.Y - LayoutEngine.PlatformThickness, pc.Z - ps.Y / 2),
                new Vector3(pc.X + ps.X / 2, pc.Y, pc.Z + ps.Y / 2),
                ln, null, false, ln.Node.TotalSize, boxes.Count));
            boxes.Add(platformBox);
            labels.Add(new LabelInfo(pc + new Vector3(0, 0.9f, -ps.Y / 2 - 0.4f), ln.Node.Name, IsDir: true));

            foreach (var t in ln.Towers)
            {
                Vector4 color;
                float emissive = 0.15f;
                if (t.IsDirPillar)
                {
                    // folder size pillar — same size ramp as files, but brighter so it reads as a folder total
                    color = SizeRamp(LayoutEngine.NormalizedSize(t.SizeBytes, reference, options.Mode));
                    emissive = 0.55f;
                }
                else if (t.IsAggregate)
                {
                    color = AggregateColor;
                }
                else if (t.File!.Kind == FsNodeKind.Symlink)
                {
                    color = SymlinkColor;
                    emissive = 0.4f;
                }
                else
                {
                    float x = LayoutEngine.NormalizedSize(t.SizeBytes, reference, options.Mode);
                    color = SizeRamp(x);
                }

                picks.Add(new PickTarget(t.Center - t.Size / 2, t.Center + t.Size / 2, ln, t.File, t.IsAggregate, t.SizeBytes, boxes.Count));
                boxes.Add(new BoxInstance(t.Center, t.Size, color, emissive));

                if (t.File is { } f && !t.IsAggregate && t.Size.Y > 2.5f)
                    labels.Add(new LabelInfo(t.Center + new Vector3(0, t.Size.Y / 2 + 0.35f, 0), f.Name, IsDir: false));
            }

            if (ln.Parent is { } parent)
            {
                var a = parent.PlatformCenter + new Vector3(0, 0, parent.PlatformSize.Y / 2);
                var b = pc + new Vector3(0, 0, -ps.Y / 2);
                var dipA = a + new Vector3(0, -1.4f, 1.8f);
                var dipB = b + new Vector3(0, -1.4f, -1.8f);
                wires.Add((a, dipA, WireColor));
                wires.Add((dipA, dipB, WireColor));
                wires.Add((dipB, b, WireColor));
            }
        });

        return new Scene
        {
            Boxes = boxes,
            Wires = wires,
            PickTargets = picks,
            Labels = labels,
            Root = root,
            LargestFile = largestFile,
        };
    }

    /// <summary>cool cyan → amber → hot red as relative size grows.</summary>
    private static Vector4 SizeRamp(float x)
    {
        Vector3 cyan = new(0.10f, 0.75f, 0.85f);
        Vector3 amber = new(1.00f, 0.68f, 0.12f);
        Vector3 red = new(1.00f, 0.16f, 0.08f);
        Vector3 c = x < 0.62f
            ? Vector3.Lerp(cyan, amber, x / 0.62f)
            : Vector3.Lerp(amber, red, (x - 0.62f) / 0.38f);
        return new Vector4(c, 1f);
    }

    private static void Walk(LayoutNode ln, Action<LayoutNode> visit)
    {
        visit(ln);
        foreach (var c in ln.Children) Walk(c, visit);
    }
}
