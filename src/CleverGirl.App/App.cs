using System.Numerics;
using CleverGirl.App.Rendering;
using CleverGirl.Core;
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
    private BoxRenderer _boxes = null!;
    private WireRenderer _wires = null!;

    private PickTarget? _hover;
    private PickTarget? _selected;
    private double _lastClickAt;
    private LayoutNode? _lastClickNode;

    private Vector2 _lastMousePos;
    private Vector2 _lookDelta;
    private float _scrollDelta;

    // scan + world state
    private readonly LayoutOptions _layoutOptions = new();
    private ScanSession? _scan;
    private ScanProgress? _progress;
    private FsNode? _focusNode;
    private Scene? _scene;
    private volatile Scene? _pendingScene;
    private bool _rebuildRunning;
    private double _lastRebuildAt = double.MinValue;
    private bool _sceneDirty;
    private bool _finalRebuildQueued;
    private bool _flyOverviewOnSwap;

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
        {
            mouse.Scroll += (_, wheel) => _scrollDelta += wheel.Y;
            mouse.Click += (m, button, pos) =>
            {
                if (button == MouseButton.Left) OnLeftClick();
            };
        }

        foreach (var keyboard in _input.Keyboards)
            keyboard.KeyDown += (kb, key, _) => OnKeyDown(key);

        _gl.Enable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Multisample);
        _gl.ClearColor(0.008f, 0.016f, 0.028f, 1f);

        _grid = new GridRenderer(_gl);
        _boxes = new BoxRenderer(_gl);
        _wires = new WireRenderer(_gl);

        if (_initialScanPath is not null)
            StartScan(_initialScanPath);

        if (_smokeTest)
            Console.WriteLine($"GL: {_gl.GetStringS(StringName.Version)} | {_gl.GetStringS(StringName.Renderer)}");
    }

    private void StartScan(string path)
    {
        var progress = new Progress<ScanProgress>(p => _progress = p);
        try
        {
            _scan = Scanner.Start(path, progress);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Scan failed: {e.Message}");
            return;
        }
        _focusNode = _scan.Root;
        _scene = null;
        _finalRebuildQueued = false;
        _camera.Position = new Vector3(0, 14, -26);
        _camera.Yaw = 0;
        _camera.Pitch = -0.35f;
    }

    /// <summary>Kick a background aggregate + layout + scene build; swap in on the render thread.</summary>
    private void MaybeRebuildScene()
    {
        bool scanRunning = _scan is { Completion.IsCompleted: false };
        bool needRebuild = _scan is not null && (_sceneDirty || scanRunning || _scene is null);
        if (_rebuildRunning || !needRebuild || _focusNode is null) return;
        if (_elapsed - _lastRebuildAt < 0.6) return;

        _rebuildRunning = true;
        _sceneDirty = false;
        _lastRebuildAt = _elapsed;
        var focus = _focusNode;
        var root = _scan!.Root;
        Task.Run(() =>
        {
            try
            {
                lock (Scanner.TreeLock)
                {
                    Scanner.Aggregate(root);
                    _pendingScene = SceneBuilder.Build(focus, _layoutOptions);
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Scene rebuild failed: {e}");
            }
            finally
            {
                _rebuildRunning = false;
            }
        });
    }

    private void OnUpdate(double dt)
    {
        _elapsed += dt;
        if (_smokeTest && _elapsed > 2.5)
            _window.Close();

        _imgui.Update((float)dt);
        UpdateCamera((float)dt);

        // one last rebuild after the scan finishes so the world reflects the full tree
        if (_scan is { Completion.IsCompleted: true } && !_finalRebuildQueued)
        {
            _finalRebuildQueued = true;
            _sceneDirty = true;
        }
        MaybeRebuildScene();

        if (_pendingScene is { } fresh)
        {
            _pendingScene = null;
            _scene = fresh;
            _hover = null; // instance indices changed
            _selected = null;
            _boxes.Upload(fresh.Boxes);
            _wires.Upload(fresh.Wires);
            if (_flyOverviewOnSwap)
            {
                _flyOverviewOnSwap = false;
                FlyOverview();
            }
        }

        UpdateHover();
    }

    private void OnLeftClick()
    {
        if (ImGui.GetIO().WantCaptureMouse || _hover is not { } hit) return;
        _selected = hit;

        if (hit.File is null && !hit.IsAggregate)
        {
            bool isDoubleClick = _elapsed - _lastClickAt < 0.40 && ReferenceEquals(_lastClickNode, hit.Dir);
            _lastClickAt = _elapsed;
            _lastClickNode = hit.Dir;

            if (isDoubleClick)
                ReRoot(hit.Dir.Node);
            else
                FlyToPlatform(hit.Dir);
        }
    }

    private void OnKeyDown(Key key)
    {
        if (ImGui.GetIO().WantCaptureKeyboard) return;
        switch (key)
        {
            case Key.Backspace when _focusNode?.Parent is { } parent:
                ReRoot(parent);
                break;
            case Key.Home when _scan is { } scan && !ReferenceEquals(_focusNode, scan.Root):
                ReRoot(scan.Root);
                break;
            case Key.F:
                FlyOverview();
                break;
        }
    }

    /// <summary>Make a directory the world root; the new scene flies to overview when it lands.</summary>
    private void ReRoot(FsNode node)
    {
        _focusNode = node;
        _sceneDirty = true;
        _flyOverviewOnSwap = true;
        _lastRebuildAt = double.MinValue; // rebuild immediately, don't wait for the throttle
    }

    private void FlyToPlatform(LayoutNode ln)
    {
        float w = MathF.Max(ln.PlatformSize.X, ln.PlatformSize.Y);
        var eye = ln.PlatformCenter + new Vector3(0, MathF.Max(5f, w * 0.5f), -(ln.PlatformSize.Y / 2 + MathF.Max(7f, w * 0.7f)));
        _camera.FlyTo(eye, ln.PlatformCenter, 1.2f);
    }

    private void FlyOverview()
    {
        if (_scene is not { } s || s.PickTargets.Count == 0) return;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var t in s.PickTargets)
        {
            min = Vector3.Min(min, t.Min);
            max = Vector3.Max(max, t.Max);
        }
        var center = (min + max) / 2;
        float span = MathF.Max(max.X - min.X, max.Z - min.Z);
        var eye = new Vector3(center.X, MathF.Max(14f, span * 0.30f), min.Z - MathF.Max(16f, span * 0.28f));
        _camera.FlyTo(eye, center with { Y = 0 }, 1.4f);
    }

    private void UpdateHover()
    {
        var previous = _hover;
        _hover = null;
        if (_scene is { } scene && !ImGui.GetIO().WantCaptureMouse)
        {
            var mouse = _input.Mice[0];
            _hover = Picking.Pick(scene, _camera,
                new Vector2(mouse.Position.X, mouse.Position.Y),
                new Vector2(_window.FramebufferSize.X, _window.FramebufferSize.Y));
        }

        if (previous?.InstanceIndex != _hover?.InstanceIndex && _scene is { } s)
        {
            if (previous is { } p && p.InstanceIndex < s.Boxes.Count)
                _boxes.SetEmissive(p.InstanceIndex, s.Boxes[p.InstanceIndex].Emissive);
            if (_hover is { } h)
                _boxes.SetEmissive(h.InstanceIndex, s.Boxes[h.InstanceIndex].Emissive + 1.1f);
        }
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
        _wires.Draw(viewProj, _camera.Position);
        _boxes.Draw(viewProj, _camera.Position, (float)_elapsed);

        if (_scene is { } scene)
        {
            var viewport = new Vector2(_window.FramebufferSize.X, _window.FramebufferSize.Y);
            Ui.Labels.Draw(scene, _camera, viewport);
            DrawHoverTooltip();
        }

        _imgui.Render();
    }

    private void DrawHoverTooltip()
    {
        if (_hover is not { } h) return;
        string text = h.File is { } file
            ? $"{file.Name} — {Util.FormatBytes(h.SizeBytes)}"
            : h.IsAggregate
                ? $"{Util.FormatBytes(h.SizeBytes)} in smaller files"
                : $"{h.Dir.Node.Name} — {Util.FormatBytes(h.Dir.Node.TotalSize)}, {h.Dir.Node.FileCount:N0} files"
                  + (h.Dir.HasUnexpandedChildren ? "  (double-click to expand)" : "")
                  + (h.Dir.Node.AccessDenied ? "  [ACCESS DENIED]" : "");
        ImGui.SetTooltip(text);
    }
}
