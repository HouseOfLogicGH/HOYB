using System.Numerics;
using Silk.NET.OpenGL;

namespace CleverGirl.App.Rendering;

/// <summary>The luminous connectors between parent and child platforms.</summary>
public sealed class WireRenderer : IDisposable
{
    private const int FloatsPerVertex = 7; // pos(3) color(4)

    private readonly GL _gl;
    private readonly ShaderProgram _shader;
    private readonly uint _vao, _vbo;
    private int _vertexCount;

    public unsafe WireRenderer(GL gl)
    {
        _gl = gl;
        _shader = new ShaderProgram(gl, Shaders.WireVs, Shaders.WireFs);
        _vao = _gl.GenVertexArray();
        _vbo = _gl.GenBuffer();
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        uint stride = FloatsPerVertex * sizeof(float);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        _gl.BindVertexArray(0);
    }

    public unsafe void Upload(IReadOnlyList<(Vector3 A, Vector3 B, Vector4 Color)> segments)
    {
        _vertexCount = segments.Count * 2;
        var data = new float[_vertexCount * FloatsPerVertex];
        int o = 0;
        foreach (var (a, b, color) in segments)
        {
            data[o++] = a.X; data[o++] = a.Y; data[o++] = a.Z;
            data[o++] = color.X; data[o++] = color.Y; data[o++] = color.Z; data[o++] = color.W;
            data[o++] = b.X; data[o++] = b.Y; data[o++] = b.Z;
            data[o++] = color.X; data[o++] = color.Y; data[o++] = color.Z; data[o++] = color.W;
        }
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* p = data)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.DynamicDraw);
        _gl.BindVertexArray(0);
    }

    public void Draw(Matrix4x4 viewProj, Vector3 camPos)
    {
        if (_vertexCount == 0) return;
        _shader.Use();
        _shader.Set("uViewProj", viewProj);
        _shader.Set("uCamPos", camPos);
        _gl.LineWidth(2f);
        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)_vertexCount);
        _gl.BindVertexArray(0);
        _gl.LineWidth(1f);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _shader.Dispose();
    }
}
