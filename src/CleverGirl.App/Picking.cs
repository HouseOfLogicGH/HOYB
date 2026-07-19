using System.Numerics;
using CleverGirl.Core;

namespace CleverGirl.App;

public static class Picking
{
    public static Vector3 MouseRay(Camera camera, Vector2 mousePx, Vector2 viewportPx)
    {
        var ndc = new Vector2(
            2f * mousePx.X / viewportPx.X - 1f,
            1f - 2f * mousePx.Y / viewportPx.Y);

        var viewProj = camera.View * camera.Projection(viewportPx.X / Math.Max(1f, viewportPx.Y));
        Matrix4x4.Invert(viewProj, out var inv);

        var near = Vector4.Transform(new Vector4(ndc, -1f, 1f), inv);
        var far = Vector4.Transform(new Vector4(ndc, 1f, 1f), inv);
        var a = new Vector3(near.X, near.Y, near.Z) / near.W;
        var b = new Vector3(far.X, far.Y, far.Z) / far.W;
        return Vector3.Normalize(b - a);
    }

    public static PickTarget? Pick(Scene scene, Camera camera, Vector2 mousePx, Vector2 viewportPx)
    {
        var dir = MouseRay(camera, mousePx, viewportPx);
        PickTarget? best = null;
        float bestT = float.PositiveInfinity;
        foreach (var target in scene.PickTargets)
        {
            if (RayMath.RayAabb(camera.Position, dir, target.Min, target.Max, out float t) && t < bestT)
            {
                bestT = t;
                best = target;
            }
        }
        return best;
    }
}
