using System.Numerics;
using HOYB.App.Rendering;
using HOYB.Core;
using HOYB.Core.Mft;
using ImGuiNET;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.OpenGL.Extensions.ImGui;
using Silk.NET.Windowing;

namespace HOYB.App;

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
    private readonly AppConfig _config = null!;
    private GridRenderer _grid = null!;
    private BoxRenderer _boxes = null!;
    private WireRenderer _wires = null!;
    private PostFx? _postFx;
    private bool _bloomEnabled = true;

    private PickTarget? _hover;
    private PickTarget? _selected;
    private readonly Ui.Splash _splash = new();
    private readonly EasterEggs _easterEggs = new();
    private string _glRenderer = "";

    internal PickTarget? SelectedTarget => _selected;
    internal FsNode? FocusNode => _focusNode;
    internal ScanProgress? Progress => _progress;
    internal bool Scanning => _scan is { Completion.IsCompleted: false };
    internal double Elapsed => _elapsed;

    internal void RequestReRoot(FsNode node) => ReRoot(node);

    internal bool HasSelection => _selected is not null;
    internal void ClearSelection() => _selected = null;

    /// <summary>Abandon the current scan and world, returning to the splash / drive picker.</summary>
    internal void BackToDrivePicker()
    {
        _scanCts?.Cancel();
        _scanCts = null;
        _scan = null;
        _scene = null;
        _pendingScene = null;
        _focusNode = null;
        _progress = null;
        _selected = null;
        _hover = null;
        _appliedHover = _appliedSelected = -1;
        _finalRebuildQueued = false;
        _elevationChoicePath = null;
        _sceneDirty = false;
    }

    internal void RequestOpen(FsNode node)
    {
        switch (FileOps.Open(node.FullPath, out string? error))
        {
            case OpResult.PermissionDenied:
                Ui.Nedry.Show($"open {node.Name}");
                break;
            case OpResult.Failed:
                Ui.Toasts.Add($"Could not open: {error}", new Vector4(1f, 0.4f, 0.3f, 1f));
                break;
        }
    }

    internal void RequestReveal(FsNode node)
    {
        if (FileOps.Reveal(node.FullPath, out string? error) != OpResult.Ok)
            Ui.Toasts.Add($"Could not reveal: {error}", new Vector4(1f, 0.4f, 0.3f, 1f));
    }

    internal void RequestDelete(FsNode node) => _pendingDelete = node;

    private FsNode? _pendingDelete;
    private bool _deleteModalOpen;

    private void DrawDialogs(Vector2 viewport)
    {
        if (_pendingDelete is not null && !_deleteModalOpen)
        {
            _deleteModalOpen = true;
            ImGui.OpenPopup("Send to Recycle Bin?");
        }

        ImGui.SetNextWindowPos(viewport / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        if (ImGui.BeginPopupModal("Send to Recycle Bin?", ref _deleteModalOpen, ImGuiWindowFlags.AlwaysAutoResize))
        {
            var node = _pendingDelete!;
            long size = node.IsDirectory ? node.TotalSize : node.SizeOnDisk;
            ImGui.TextWrapped(node.FullPath);
            ImGui.Text(node.IsDirectory
                ? $"{Util.FormatBytes(size)}, {node.FileCount:N0} files"
                : Util.FormatBytes(size));
            ImGui.Spacing();

            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.5f, 0.12f, 0.1f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.7f, 0.16f, 0.12f, 1f));
            bool confirmed = ImGui.Button("Send to Recycle Bin", new Vector2(170, 0));
            ImGui.PopStyleColor(2);
            ImGui.SameLine();
            bool cancelled = ImGui.Button("Cancel", new Vector2(90, 0));

            if (confirmed)
            {
                ExecuteDelete(node);
                _deleteModalOpen = false;
            }
            if (confirmed || cancelled)
            {
                _pendingDelete = null;
                _deleteModalOpen = false;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        else if (_deleteModalOpen == false)
        {
            _pendingDelete = null; // modal dismissed some other way
        }

        Ui.Nedry.Draw(_elapsed, viewport);
    }

    private void DrawElevationPrompt(Vector2 viewport)
    {
        if (_elevationChoicePath is not null && !_elevationModalOpen)
        {
            _elevationModalOpen = true;
            ImGui.OpenPopup("Raptor speed?");
        }

        ImGui.SetNextWindowPos(viewport / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        if (!ImGui.BeginPopupModal("Raptor speed?", ref _elevationModalOpen, ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (!_elevationModalOpen) _elevationChoicePath = null; // dismissed → back to splash
            return;
        }

        string path = _elevationChoicePath!;
        ImGui.TextWrapped($"Scan {path} at raptor speed?");
        ImGui.TextDisabled("The MFT fast scan reads the NTFS Master File Table directly\nand needs Administrator rights. Whole-drive scans finish in seconds.");
        ImGui.Spacing();

        if (ImGui.Button("Relaunch as Administrator", new Vector2(210, 0)))
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
                {
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true,
                    Verb = "runas",
                });
                _window.Close();
            }
            catch (System.ComponentModel.Win32Exception) // 1223 = UAC declined
            {
                Ui.Toasts.Add("Staying un-elevated — using the normal scan", new Vector4(1f, 0.75f, 0.2f, 1f));
                var p = path;
                _elevationChoicePath = null;
                _elevationModalOpen = false;
                ImGui.CloseCurrentPopup();
                StartScan(p, skipElevationPrompt: true);
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Continue without", new Vector2(140, 0)))
        {
            var p = path;
            _elevationChoicePath = null;
            _elevationModalOpen = false;
            ImGui.CloseCurrentPopup();
            StartScan(p, skipElevationPrompt: true);
        }
        ImGui.EndPopup();
    }

    private void ExecuteDelete(FsNode node)
    {
        switch (Trash.MoveToTrash(node.FullPath, out string? error))
        {
            case OpResult.Ok:
                lock (Scanner.TreeLock)
                {
                    node.Parent?.Children.Remove(node);
                }
                _selected = null;
                _sceneDirty = true;
                Ui.Toasts.Add($"{node.Name} sent to the Recycle Bin", new Vector4(0.4f, 0.95f, 0.55f, 1f));
                break;
            case OpResult.PermissionDenied:
                Ui.Nedry.Show($"delete {node.Name}");
                break;
            case OpResult.Failed:
                Ui.Toasts.Add($"Delete failed: {error}", new Vector4(1f, 0.4f, 0.3f, 1f));
                break;
        }
    }

    private Vector2 _lastMousePos;
    private Vector2 _lookDelta;
    private float _scrollDelta;

    // scan + world state
    private LayoutOptions _layoutOptions = new();
    private CancellationTokenSource? _scanCts;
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
        _config = AppConfig.Load();
        _initialScanPath = scanPath;
        _smokeTest = smokeTest;
        if (smokeTest && double.TryParse(Environment.GetEnvironmentVariable("CG_SMOKE_SECONDS"), out double s))
            _smokeSeconds = s;

        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(1280, 720),
            Title = "Hold Onto Your Bytes",
            API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3)),
            Samples = 4,
            VSync = true,
        };
        _window = Window.Create(options);
        _window.Load += OnLoad;
        _window.Update += OnUpdate;
        _window.Render += OnRender;
        _window.FramebufferResize += s =>
        {
            _gl.Viewport(s);
            _postFx?.Resize(s.X, s.Y);
        };
    }

    public void Run() => _window.Run();

    private void OnLoad()
    {
        _gl = _window.CreateOpenGL();
        _input = _window.CreateInput();
        _imgui = new ImGuiController(_gl, _window, _input);

        foreach (var mouse in _input.Mice)
        {
            mouse.DoubleClickTime = 300; // snappier single-click select (Silk delays Click by this window)
            mouse.Scroll += (_, wheel) => _scrollDelta += wheel.Y;
            mouse.Click += (m, button, pos) =>
            {
                if (button == MouseButton.Left) OnLeftClick();
            };
            // Silk emits DoubleClick as its own event (not a second Click), so re-root here.
            mouse.DoubleClick += (m, button, pos) =>
            {
                if (button == MouseButton.Left) OnDoubleClick();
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
        _glRenderer = _gl.GetStringS(StringName.Renderer);
        try
        {
            _postFx = new PostFx(_gl, _window.FramebufferSize.X, _window.FramebufferSize.Y);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Bloom unavailable: {e.Message}");
        }

        if (_initialScanPath is not null)
            StartScan(_initialScanPath);

        if (_smokeTest)
            Console.WriteLine($"GL: {_gl.GetStringS(StringName.Version)} | {_gl.GetStringS(StringName.Renderer)}");
    }

    private string? _elevationChoicePath;
    private bool _elevationModalOpen;
    private string? _lastNoteToasted;

    private void StartScan(string path, bool skipElevationPrompt = false)
    {
        // NTFS drive root without elevation: offer the raptor-speed MFT relaunch first
        if (!skipElevationPrompt && OperatingSystem.IsWindows()
            && !MftScanner.IsElevated && MftScanner.IsNtfsVolumeRoot(path))
        {
            _elevationChoicePath = path;
            return;
        }

        var progress = new Progress<ScanProgress>(p =>
        {
            _progress = p;
            if (p.Note is not null && p.Note != "MFT" && p.Note != _lastNoteToasted)
            {
                _lastNoteToasted = p.Note;
                Ui.Toasts.Add(p.Note, new Vector4(1f, 0.75f, 0.2f, 1f), 6);
            }
        });
        try
        {
            _scanCts = new CancellationTokenSource();
            _scan = Scanner.Start(path, progress, _scanCts.Token);
        }
        catch (Exception e)
        {
            Ui.Toasts.Add($"Scan failed: {e.Message}", new Vector4(1f, 0.4f, 0.3f, 1f));
            return;
        }
        Ui.Toasts.Add("Hold onto your butts.", new Vector4(1f, 0.85f, 0.3f, 1f), 4.5);
        _easterEggs.Reset();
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

    private int _frames;
    private double _fpsWindowStart;

    private void OnUpdate(double dt)
    {
        _elapsed += dt;
        if (_smokeTest && _elapsed > _smokeSeconds)
            _window.Close();

        _frames++;
        if (_elapsed - _fpsWindowStart >= 1.0)
        {
            double fps = _frames / (_elapsed - _fpsWindowStart);
            _window.Title = $"HOYB — {fps:0} fps";
            if (_smokeTest) Console.WriteLine($"fps: {fps:0}");
            _frames = 0;
            _fpsWindowStart = _elapsed;
        }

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
            _appliedHover = _appliedSelected = -1;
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

    /// <summary>Single click: select the target and travel to its folder (a file travels to its parent folder).</summary>
    private void OnLeftClick()
    {
        if (ImGui.GetIO().WantCaptureMouse) return;
        if (_hover is not { } hit)
        {
            _selected = null; // clicking empty space clears the selection
            return;
        }
        _selected = hit;
        if (_scene is { } scene)
            _easterEggs.OnSelect(hit, scene);

        // hit.Dir is the platform the target belongs to: the folder itself, or a file's parent folder.
        FlyToPlatform(hit.Dir);
    }

    /// <summary>Double click: enter the folder (a file enters its parent folder), re-rooting the world there.</summary>
    private void OnDoubleClick()
    {
        if (ImGui.GetIO().WantCaptureMouse || _hover is not { } hit) return;
        if (hit.Dir.IsAggregateDirs) return; // "+ N folders" is synthetic — can't enter it
        _selected = hit;
        ReRoot(hit.Dir.Node);
    }

    private void OnKeyDown(Key key)
    {
        if (ImGui.GetIO().WantCaptureKeyboard) return;
        switch (key)
        {
            case Key.Escape when _selected is not null:
                _selected = null;
                break;
            case Key.Backspace when _focusNode?.Parent is { } parent:
                ReRoot(parent);
                break;
            case Key.Home when _scan is { } scan && !ReferenceEquals(_focusNode, scan.Root):
                ReRoot(scan.Root);
                break;
            case Key.F:
                FlyOverview();
                break;
            case Key.F1:
                Ui.About.Toggle();
                break;
            case Key.F2:
                Ui.Settings.Toggle();
                break;
            case Key.B:
                _bloomEnabled = !_bloomEnabled;
                break;
            case Key.L:
                ToggleHeightMode();
                break;
        }
    }

    private void ToggleHeightMode()
    {
        var mode = _layoutOptions.Mode == HeightMode.Linear ? HeightMode.Logarithmic : HeightMode.Linear;
        _layoutOptions = _layoutOptions with { Mode = mode };
        _sceneDirty = true;
        _lastRebuildAt = double.MinValue;
        Ui.Toasts.Add(mode == HeightMode.Linear
            ? "Height: linear (size to scale)"
            : "Height: logarithmic (small files stay visible)",
            new Vector4(0.65f, 0.95f, 1f, 1f));
    }

    /// <summary>Make a directory the world root; the new scene flies to overview when it lands.</summary>
    private void ReRoot(FsNode node)
    {
        if (node.FullPath.EndsWith("::collapsed", StringComparison.Ordinal)) return; // synthetic aggregate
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
        float span = MathF.Max(max.X - min.X, max.Z - min.Z);
        // The focused folder's own platform is always at the scene origin
        // (Layout.cs: "children fan out toward +Z from the focus root,
        // which is centered at the origin") — aim here, not at the
        // bounding-box center of the children, so zooming in afterward
        // approaches the folder itself.
        var eye = new Vector3(0, MathF.Max(14f, span * 0.30f), min.Z - MathF.Max(16f, span * 0.28f));
        _camera.FlyTo(eye, Vector3.Zero, 1.4f);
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
                new Vector2(_window.Size.X, _window.Size.Y));
        }

        ApplyHighlights();
    }

    private int _appliedHover = -1, _appliedSelected = -1;

    private void ApplyHighlights()
    {
        if (_scene is not { } s) return;
        int hover = _hover?.InstanceIndex ?? -1;
        int selected = _selected?.InstanceIndex ?? -1;
        if (hover == _appliedHover && selected == _appliedSelected) return;

        foreach (int old in stackalloc[] { _appliedHover, _appliedSelected })
            if (old >= 0 && old < s.Boxes.Count && old != hover && old != selected)
                _boxes.SetEmissive(old, s.Boxes[old].Emissive);

        if (selected >= 0 && selected < s.Boxes.Count)
            _boxes.SetEmissive(selected, s.Boxes[selected].Emissive + 1.6f);
        if (hover >= 0 && hover < s.Boxes.Count && hover != selected)
            _boxes.SetEmissive(hover, s.Boxes[hover].Emissive + 1.0f);

        _appliedHover = hover;
        _appliedSelected = selected;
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
        if (_config.InvertLookX)
            _lookDelta.X = -_lookDelta.X;
        if (_config.InvertLookY)
            _lookDelta.Y = -_lookDelta.Y;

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
        float aspect = _window.FramebufferSize.X / (float)Math.Max(1, _window.FramebufferSize.Y);
        var viewProj = _camera.View * _camera.Projection(aspect);

        bool bloom = _bloomEnabled && _postFx is { Available: true };
        if (bloom) _postFx!.BeginScene();

        _gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));
        _grid.Draw(viewProj, _camera.Position);
        _wires.Draw(viewProj, _camera.Position);
        _boxes.Draw(viewProj, _camera.Position, (float)_elapsed);

        if (bloom) _postFx!.EndScene();

        var viewportSize = ImGui.GetIO().DisplaySize;

        if (_scene is { } scene)
        {
            Ui.Labels.Draw(scene, _camera, viewportSize);
            DrawHoverTooltip();
        }

        if (_scan is null)
        {
            if (_splash.Draw(dt, viewportSize) is { } chosenPath)
                StartScan(chosenPath);
        }
        else
        {
            Ui.Hud.Draw(this, viewportSize);
            DrawDialogs(viewportSize);
        }

        DrawElevationPrompt(viewportSize);
        Ui.About.Draw(_glRenderer, viewportSize);
        Ui.Settings.Draw(_config, viewportSize);
        Ui.Toasts.Draw(dt, viewportSize);

        _imgui.Render();

        // in smoke-test mode, dump what was actually rendered for automated verification
        if (_smokeTest && _elapsed > _nextDumpAt)
        {
            _nextDumpAt = _elapsed + 2.0;
            DumpFramebuffer(Path.Combine(Path.GetTempPath(), "clevergirl-fb.bmp"));
        }
    }

    private double _nextDumpAt = 1.5;
    private double _smokeSeconds = 8;

    private unsafe void DumpFramebuffer(string path)
    {
        int w = _window.FramebufferSize.X, h = _window.FramebufferSize.Y;
        var pixels = new byte[w * h * 3];
        _gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
        fixed (byte* p = pixels)
            _gl.ReadPixels(0, 0, (uint)w, (uint)h, PixelFormat.Bgr, PixelType.UnsignedByte, p);

        int rowPad = (4 - w * 3 % 4) % 4;
        int dataSize = (w * 3 + rowPad) * h;
        using var bw = new BinaryWriter(File.Create(path));
        bw.Write((ushort)0x4D42);                  // BM
        bw.Write(54 + dataSize); bw.Write(0); bw.Write(54);
        bw.Write(40); bw.Write(w); bw.Write(h);    // bottom-up, matches ReadPixels order
        bw.Write((ushort)1); bw.Write((ushort)24);
        bw.Write(0); bw.Write(dataSize); bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
        var pad = new byte[rowPad];
        for (int y = 0; y < h; y++)
        {
            bw.Write(pixels, y * w * 3, w * 3);
            bw.Write(pad);
        }
        Console.WriteLine($"framebuffer {w}x{h} dumped to {path}");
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
