using System.Numerics;
using Silk.NET.OpenGL;

namespace CleverGirl.App.Rendering;

public sealed class ShaderProgram : IDisposable
{
    private readonly GL _gl;
    public uint Handle { get; }

    public ShaderProgram(GL gl, string vertexSource, string fragmentSource)
    {
        _gl = gl;
        uint vs = Compile(ShaderType.VertexShader, vertexSource);
        uint fs = Compile(ShaderType.FragmentShader, fragmentSource);
        Handle = _gl.CreateProgram();
        _gl.AttachShader(Handle, vs);
        _gl.AttachShader(Handle, fs);
        _gl.LinkProgram(Handle);
        _gl.GetProgram(Handle, ProgramPropertyARB.LinkStatus, out int ok);
        if (ok == 0)
            throw new InvalidOperationException($"Shader link failed: {_gl.GetProgramInfoLog(Handle)}");
        _gl.DetachShader(Handle, vs);
        _gl.DetachShader(Handle, fs);
        _gl.DeleteShader(vs);
        _gl.DeleteShader(fs);
    }

    private uint Compile(ShaderType type, string source)
    {
        uint shader = _gl.CreateShader(type);
        _gl.ShaderSource(shader, source);
        _gl.CompileShader(shader);
        _gl.GetShader(shader, ShaderParameterName.CompileStatus, out int ok);
        if (ok == 0)
            throw new InvalidOperationException($"{type} compile failed: {_gl.GetShaderInfoLog(shader)}");
        return shader;
    }

    public void Use() => _gl.UseProgram(Handle);

    private int Loc(string name) => _gl.GetUniformLocation(Handle, name);

    public unsafe void Set(string name, Matrix4x4 m) => _gl.UniformMatrix4(Loc(name), 1, false, (float*)&m);
    public void Set(string name, Vector2 v) => _gl.Uniform2(Loc(name), v.X, v.Y);
    public void Set(string name, Vector3 v) => _gl.Uniform3(Loc(name), v.X, v.Y, v.Z);
    public void Set(string name, Vector4 v) => _gl.Uniform4(Loc(name), v.X, v.Y, v.Z, v.W);
    public void Set(string name, float f) => _gl.Uniform1(Loc(name), f);
    public void Set(string name, int i) => _gl.Uniform1(Loc(name), i);

    public void Dispose() => _gl.DeleteProgram(Handle);
}
