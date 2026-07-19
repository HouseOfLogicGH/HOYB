using System.Numerics;
using Silk.NET.OpenGL;

namespace CleverGirl.App.Rendering;

/// <summary>Fog-faded reference grid on y=0, following the camera so it feels infinite.</summary>
public sealed class GridRenderer : IDisposable
{
    private const float Extent = 900f;

    private readonly GL _gl;
    private readonly ShaderProgram _shader;
    private readonly uint _vao, _vbo;

    private const string Vs = """
        #version 330 core
        layout(location = 0) in vec2 aPos;
        uniform mat4 uViewProj;
        uniform vec2 uCenter;
        out vec3 vWorld;
        void main() {
            vec3 world = vec3(aPos.x + uCenter.x, 0.0, aPos.y + uCenter.y);
            vWorld = world;
            gl_Position = uViewProj * vec4(world, 1.0);
        }
        """;

    private const string Fs = """
        #version 330 core
        in vec3 vWorld;
        uniform vec3 uCamPos;
        out vec4 FragColor;

        float gridLine(vec2 p, float scale) {
            vec2 c = p / scale;
            vec2 g = abs(fract(c - 0.5) - 0.5) / fwidth(c);
            return 1.0 - min(min(g.x, g.y), 1.0);
        }

        void main() {
            float minor = gridLine(vWorld.xz, 4.0) * 0.35;
            float major = gridLine(vWorld.xz, 20.0) * 0.8;
            float line = max(minor, major);
            float dist = distance(vWorld.xz, uCamPos.xz);
            float fade = exp(-dist / 260.0);
            vec3 color = vec3(0.0, 0.35, 0.40) * line * fade;
            if (line * fade < 0.01) discard;
            FragColor = vec4(color, 1.0);
        }
        """;

    public unsafe GridRenderer(GL gl)
    {
        _gl = gl;
        _shader = new ShaderProgram(gl, Vs, Fs);

        float e = Extent;
        float[] quad = { -e, -e,  e, -e,  e, e,   -e, -e,  e, e,  -e, e };
        _vao = _gl.GenVertexArray();
        _vbo = _gl.GenBuffer();
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* p = quad)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(quad.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 2 * sizeof(float), (void*)0);
        _gl.BindVertexArray(0);
    }

    public void Draw(Matrix4x4 viewProj, Vector3 camPos)
    {
        _shader.Use();
        _shader.Set("uViewProj", viewProj);
        // snap to the major-grid interval so lines don't swim as the camera moves
        _shader.Set("uCenter", new Vector2(MathF.Round(camPos.X / 20f) * 20f, MathF.Round(camPos.Z / 20f) * 20f));
        _shader.Set("uCamPos", camPos);
        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
        _gl.BindVertexArray(0);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _shader.Dispose();
    }
}
