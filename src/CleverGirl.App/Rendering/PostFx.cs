using Silk.NET.OpenGL;

namespace CleverGirl.App.Rendering;

/// <summary>HDR scene buffer → bright pass → half-res gaussian blur → additive composite.</summary>
public sealed class PostFx : IDisposable
{
    private readonly GL _gl;
    private readonly ShaderProgram _bright, _blur, _composite;
    private readonly uint _fullscreenVao;

    private uint _sceneFbo, _sceneColor, _sceneDepth;
    private uint[] _pingFbo = new uint[2];
    private uint[] _pingColor = new uint[2];
    private int _width, _height;

    public bool Available { get; private set; } = true;

    private const string FullscreenVs = """
        #version 330 core
        out vec2 vUv;
        void main() {
            // single fullscreen triangle
            vec2 pos = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            vUv = pos;
            gl_Position = vec4(pos * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    private const string BrightFs = """
        #version 330 core
        in vec2 vUv;
        uniform sampler2D uScene;
        out vec4 FragColor;
        void main() {
            vec3 c = texture(uScene, vUv).rgb;
            float lum = dot(c, vec3(0.2126, 0.7152, 0.0722));
            FragColor = vec4(c * smoothstep(0.55, 1.0, lum), 1.0);
        }
        """;

    private const string BlurFs = """
        #version 330 core
        in vec2 vUv;
        uniform sampler2D uSource;
        uniform vec2 uDir; // (1/w, 0) or (0, 1/h)
        out vec4 FragColor;
        void main() {
            float w[5] = float[](0.227027, 0.1945946, 0.1216216, 0.054054, 0.016216);
            vec3 sum = texture(uSource, vUv).rgb * w[0];
            for (int i = 1; i < 5; i++) {
                sum += texture(uSource, vUv + uDir * float(i)).rgb * w[i];
                sum += texture(uSource, vUv - uDir * float(i)).rgb * w[i];
            }
            FragColor = vec4(sum, 1.0);
        }
        """;

    private const string CompositeFs = """
        #version 330 core
        in vec2 vUv;
        uniform sampler2D uScene;
        uniform sampler2D uBloom;
        out vec4 FragColor;
        void main() {
            vec3 c = texture(uScene, vUv).rgb + texture(uBloom, vUv).rgb * 0.85;
            FragColor = vec4(c, 1.0);
        }
        """;

    public PostFx(GL gl, int width, int height)
    {
        _gl = gl;
        try
        {
            _bright = new ShaderProgram(gl, FullscreenVs, BrightFs);
            _blur = new ShaderProgram(gl, FullscreenVs, BlurFs);
            _composite = new ShaderProgram(gl, FullscreenVs, CompositeFs);
            _fullscreenVao = _gl.GenVertexArray();
            Resize(width, height);
        }
        catch
        {
            Available = false;
            throw;
        }
    }

    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        _width = width;
        _height = height;
        DeleteTargets();

        _sceneColor = CreateColorTexture(width, height);
        _sceneDepth = _gl.GenRenderbuffer();
        _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _sceneDepth);
        _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)width, (uint)height);

        _sceneFbo = _gl.GenFramebuffer();
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _sceneFbo);
        _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _sceneColor, 0);
        _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _sceneDepth);
        bool ok = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) == GLEnum.FramebufferComplete;

        for (int i = 0; i < 2 && ok; i++)
        {
            _pingColor[i] = CreateColorTexture(width / 2, height / 2);
            _pingFbo[i] = _gl.GenFramebuffer();
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _pingFbo[i]);
            _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _pingColor[i], 0);
            ok = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) == GLEnum.FramebufferComplete;
        }

        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        Available = ok;
    }

    private uint CreateColorTexture(int width, int height)
    {
        uint tex = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, tex);
        unsafe
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba16f, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.Float, null);
        }
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        return tex;
    }

    /// <summary>Redirect scene rendering into the HDR buffer.</summary>
    public void BeginScene()
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _sceneFbo);
        _gl.Viewport(0, 0, (uint)_width, (uint)_height);
    }

    /// <summary>Bright-pass + blur + composite to the default framebuffer.</summary>
    public void EndScene()
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.BindVertexArray(_fullscreenVao);

        // bright pass into ping[0] at half res
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _pingFbo[0]);
        _gl.Viewport(0, 0, (uint)(_width / 2), (uint)(_height / 2));
        _bright.Use();
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, _sceneColor);
        _bright.Set("uScene", 0);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);

        // two blur iterations (H then V, twice)
        for (int i = 0; i < 4; i++)
        {
            int src = i % 2, dst = 1 - src;
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _pingFbo[dst]);
            _blur.Use();
            _gl.BindTexture(TextureTarget.Texture2D, _pingColor[src]);
            _blur.Set("uSource", 0);
            _blur.Set("uDir", i % 2 == 0
                ? new System.Numerics.Vector2(2f / _width, 0)
                : new System.Numerics.Vector2(0, 2f / _height));
            _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        }

        // composite to screen
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _gl.Viewport(0, 0, (uint)_width, (uint)_height);
        _composite.Use();
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, _sceneColor);
        _composite.Set("uScene", 0);
        _gl.ActiveTexture(TextureUnit.Texture1);
        _gl.BindTexture(TextureTarget.Texture2D, _pingColor[0]);
        _composite.Set("uBloom", 1);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);

        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindVertexArray(0);
        _gl.Enable(EnableCap.DepthTest);
    }

    private void DeleteTargets()
    {
        if (_sceneFbo != 0) _gl.DeleteFramebuffer(_sceneFbo);
        if (_sceneColor != 0) _gl.DeleteTexture(_sceneColor);
        if (_sceneDepth != 0) _gl.DeleteRenderbuffer(_sceneDepth);
        for (int i = 0; i < 2; i++)
        {
            if (_pingFbo[i] != 0) _gl.DeleteFramebuffer(_pingFbo[i]);
            if (_pingColor[i] != 0) _gl.DeleteTexture(_pingColor[i]);
        }
    }

    public void Dispose()
    {
        DeleteTargets();
        _bright.Dispose();
        _blur.Dispose();
        _composite.Dispose();
        _gl.DeleteVertexArray(_fullscreenVao);
    }
}
