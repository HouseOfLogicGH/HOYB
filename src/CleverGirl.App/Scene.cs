using System.Numerics;
using CleverGirl.Core;

namespace CleverGirl.App;

public readonly record struct BoxInstance(Vector3 Center, Vector3 Size, Vector4 Color, float Emissive);

/// <summary>Something the mouse can hit: a platform (File == null) or a tower.</summary>
public readonly record struct PickTarget(Vector3 Min, Vector3 Max, LayoutNode Dir, FsNode? File, bool IsAggregate, long SizeBytes, int InstanceIndex);

public readonly record struct LabelInfo(Vector3 WorldPos, string Text, bool IsDir);

public sealed class Scene
{
    public required List<BoxInstance> Boxes { get; init; }
    public required List<(Vector3 A, Vector3 B, Vector4 Color)> Wires { get; init; }
    public required List<PickTarget> PickTargets { get; init; }
    public required List<LabelInfo> Labels { get; init; }
    public required LayoutNode Root { get; init; }
    public FsNode? LargestFile { get; init; }
}
