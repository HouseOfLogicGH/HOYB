using System.Numerics;
using CleverGirl.App.Rendering;
using ImGuiNET;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.OpenGL.Extensions.ImGui;
using Silk.NET.Windowing;

namespace CleverGirl.App;

public sealed class App
{
    private readonly string? _initialScanPath;
    private readonly bool _smokeTest;
    private double _elapsed;

    private IWindow _window = null!;
    private GL _gl = null!;
    private IInputContext _input = null!;
    private ImGuiController _imgui = null!;

    private readonly Camera _camera = new();
    private GridRenderer _grid = null!;

    private Vector2 _lastMousePos;
    private Vector2 _lookDelta;
    private float _scrollDelta;

    public App(string? scanPath, bool smokeTest = false)
    {
        _initialScanPath = scanPath;
        _smokeTest = smokeTest;

        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(1600, 900),
            Title = "CleverGirl",
            API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3)),
            Samples = 4,
            VSync = true,
        };
        _window = Window.Create(options);
        _window.Load += OnLoad;
        _window.Update += OnUpdate;
        _window.Render += OnRender;
        _window.FramebufferResize += s => _gl.Viewport(s);
    }

    public void Run() => _window.Run();

    private void OnLoad()
    {
        _gl = _window.CreateOpenGL();
        _input = _window.CreateInput();
        _imgui = new ImGuiController(_gl, _window, _input);

        foreach (var mouse in _input.Mice)
            mouse.Scroll += (_, wheel) => _scrollDelta += wheel.Y;

        _gl.Enable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Multisample);
        _gl.ClearColor(0.008f, 0.016f, 0.028f, 1f);

        _grid = new GridRenderer(_gl);

        if (_smokeTest)
            Console.WriteLine($"GL: {_gl.GetStringS(StringName.Version)} | {_gl.GetStringS(StringName.Renderer)}");
    }

    private void OnUpdate(double dt)
    {
        _elapsed += dt;
        if (_smokeTest && _elapsed > 2.5)
            _window.Close();

        _imgui.Update((float)dt);
        UpdateCamera((float)dt);
    }

    private void UpdateCamera(float dt)
    {
        var io = ImGui.GetIO();
        var keyboard = _input.Keyboards[0];
        var mouse = _input.Mice[0];

        // right-mouse drag = look
        var pos = new Vector2(mouse.Position.X, mouse.Position.Y);
        _lookDelta = mouse.IsButtonPressed(MouseButton.Right) && !io.WantCaptureMouse
            ? pos - _lastMousePos
            : Vector2.Zero;
        _lastMousePos = pos;

        var move = Vector3.Zero;
        if (!io.WantCaptureKeyboard)
        {
            if (keyboard.IsKeyPressed(Key.W)) move.Z += 1;
            if (keyboard.IsKeyPressed(Key.S)) move.Z -= 1;
            if (keyboard.IsKeyPressed(Key.A)) move.X -= 1;
            if (keyboard.IsKeyPressed(Key.D)) move.X += 1;
            if (keyboard.IsKeyPressed(Key.E) || keyboard.IsKeyPressed(Key.Space)) move.Y += 1;
            if (keyboard.IsKeyPressed(Key.Q) || keyboard.IsKeyPressed(Key.ControlLeft)) move.Y -= 1;
            if (keyboard.IsKeyPressed(Key.ShiftLeft)) move *= 3f;
        }

        float scroll = io.WantCaptureMouse ? 0 : _scrollDelta;
        _scrollDelta = 0;

        _camera.Update(dt, move, _lookDelta, scroll);
    }

    private void OnRender(double dt)
    {
        _gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));

        float aspect = _window.FramebufferSize.X / (float)Math.Max(1, _window.FramebufferSize.Y);
        var viewProj = _camera.View * _camera.Projection(aspect);

        _grid.Draw(viewProj, _camera.Position);

        _imgui.Render();
    }
}
