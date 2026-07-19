using System.Numerics;
using Silk.NET.OpenGL;

namespace CleverGirl.App.Rendering;

/// <summary>All platforms and towers in a single instanced draw call.</summary>
public sealed class BoxRenderer : IDisposable
{
    private const int FloatsPerInstance = 11; // center(3) size(3) color(4) emissive(1)

    private readonly GL _gl;
    private readonly ShaderProgram _shader;
    private readonly uint _vao, _cubeVbo, _instanceVbo;
    private int _instanceCount;
    private float[] _staging = Array.Empty<float>();

    public unsafe BoxRenderer(GL gl)
    {
        _gl = gl;
        _shader = new ShaderProgram(gl, Shaders.BoxVs, Shaders.BoxFs);

        // 36 verts: pos(3) + normal(3), unit cube [-0.5, 0.5]
        float[] cube = BuildCube();

        _vao = _gl.GenVertexArray();
        _cubeVbo = _gl.GenBuffer();
        _instanceVbo = _gl.GenBuffer();

        _gl.BindVertexArray(_vao);

        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _cubeVbo);
        fixed (float* p = cube)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(cube.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)0);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)(3 * sizeof(float)));

        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceVbo);
        uint stride = FloatsPerInstance * sizeof(float);
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(3);
        _gl.VertexAttribPointer(3, 3, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        _gl.EnableVertexAttribArray(4);
        _gl.VertexAttribPointer(4, 4, VertexAttribPointerType.Float, false, stride, (void*)(6 * sizeof(float)));
        _gl.EnableVertexAttribArray(5);
        _gl.VertexAttribPointer(5, 1, VertexAttribPointerType.Float, false, stride, (void*)(10 * sizeof(float)));
        for (uint loc = 2; loc <= 5; loc++)
            _gl.VertexAttribDivisor(loc, 1);

        _gl.BindVertexArray(0);
    }

    public unsafe void Upload(IReadOnlyList<BoxInstance> instances)
    {
        _instanceCount = instances.Count;
        int needed = _instanceCount * FloatsPerInstance;
        if (_staging.Length < needed)
            _staging = new float[Math.Max(needed, 1024)];

        for (int i = 0; i < instances.Count; i++)
        {
            var b = instances[i];
            int o = i * FloatsPerInstance;
            _staging[o + 0] = b.Center.X; _staging[o + 1] = b.Center.Y; _staging[o + 2] = b.Center.Z;
            _staging[o + 3] = b.Size.X; _staging[o + 4] = b.Size.Y; _staging[o + 5] = b.Size.Z;
            _staging[o + 6] = b.Color.X; _staging[o + 7] = b.Color.Y; _staging[o + 8] = b.Color.Z; _staging[o + 9] = b.Color.W;
            _staging[o + 10] = b.Emissive;
        }

        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceVbo);
        fixed (float* p = _staging)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(needed * sizeof(float)), p, BufferUsageARB.DynamicDraw);
    }

    /// <summary>Boost one instance's emissive in place (hover/selection highlight).</summary>
    public unsafe void SetEmissive(int instanceIndex, float emissive)
    {
        if (instanceIndex < 0 || instanceIndex >= _instanceCount) return;
        _staging[instanceIndex * FloatsPerInstance + 10] = emissive;
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceVbo);
        _gl.BufferSubData(BufferTargetARB.ArrayBuffer,
            (nint)((instanceIndex * FloatsPerInstance + 10) * sizeof(float)),
            sizeof(float), &emissive);
    }

    public void Draw(Matrix4x4 viewProj, Vector3 camPos, float time)
    {
        if (_instanceCount == 0) return;
        _shader.Use();
        _shader.Set("uViewProj", viewProj);
        _shader.Set("uCamPos", camPos);
        _shader.Set("uTime", time);
        _gl.BindVertexArray(_vao);
        _gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 36, (uint)_instanceCount);
        _gl.BindVertexArray(0);
    }

    private static float[] BuildCube()
    {
        (float x, float y, float z)[] n =
        {
            (0, 0, -1), (0, 0, 1), (-1, 0, 0), (1, 0, 0), (0, -1, 0), (0, 1, 0)
        };
        // four corners per face, CCW when viewed from outside
        float[][] faces =
        {
            new[] { .5f,-.5f,-.5f,  -.5f,-.5f,-.5f,  -.5f,.5f,-.5f,   .5f,.5f,-.5f },  // -Z
            new[] { -.5f,-.5f,.5f,   .5f,-.5f,.5f,    .5f,.5f,.5f,   -.5f,.5f,.5f },   // +Z
            new[] { -.5f,-.5f,-.5f, -.5f,-.5f,.5f,   -.5f,.5f,.5f,   -.5f,.5f,-.5f },  // -X
            new[] { .5f,-.5f,.5f,    .5f,-.5f,-.5f,   .5f,.5f,-.5f,   .5f,.5f,.5f },   // +X
            new[] { -.5f,-.5f,-.5f,  .5f,-.5f,-.5f,   .5f,-.5f,.5f,  -.5f,-.5f,.5f },  // -Y
            new[] { -.5f,.5f,.5f,    .5f,.5f,.5f,     .5f,.5f,-.5f,  -.5f,.5f,-.5f },  // +Y
        };
        var verts = new List<float>(36 * 6);
        for (int f = 0; f < 6; f++)
        {
            int[] idx = { 0, 1, 2, 0, 2, 3 };
            foreach (int i in idx)
            {
                verts.Add(faces[f][i * 3]);
                verts.Add(faces[f][i * 3 + 1]);
                verts.Add(faces[f][i * 3 + 2]);
                verts.Add(n[f].x);
                verts.Add(n[f].y);
                verts.Add(n[f].z);
            }
        }
        return verts.ToArray();
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_cubeVbo);
        _gl.DeleteBuffer(_instanceVbo);
        _shader.Dispose();
    }
}
