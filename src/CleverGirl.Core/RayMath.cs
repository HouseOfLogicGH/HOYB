using System.Numerics;

namespace CleverGirl.Core;

public static class RayMath
{
    /// <summary>Slab-method ray/AABB intersection. t is the entry distance (0 when the origin is inside).</summary>
    public static bool RayAabb(Vector3 origin, Vector3 dir, Vector3 min, Vector3 max, out float t)
    {
        float tmin = 0f, tmax = float.PositiveInfinity;
        for (int i = 0; i < 3; i++)
        {
            if (Math.Abs(dir[i]) < 1e-9f)
            {
                if (origin[i] < min[i] || origin[i] > max[i]) { t = 0; return false; }
            }
            else
            {
                float t1 = (min[i] - origin[i]) / dir[i];
                float t2 = (max[i] - origin[i]) / dir[i];
                if (t1 > t2) (t1, t2) = (t2, t1);
                tmin = Math.Max(tmin, t1);
                tmax = Math.Min(tmax, t2);
                if (tmin > tmax) { t = 0; return false; }
            }
        }
        t = tmin;
        return true;
    }
}
