# CleverGirl Implementation Plan

> **Renamed 2026-07-21:** This project was originally **CleverGirl** and is now
> **Hold Onto Your Bytes (HOYB)**. Namespaces (`CleverGirl.Core` → `HOYB.Core`),
> project folders (`src/CleverGirl.App` → `src/HOYB.App`), the solution
> (`HOYB.sln`), the executable (`HOYB.exe`), and the GitHub repo
> (`HouseOfLogicGH/HOYB`) all use the new name. This historical document is
> otherwise unchanged.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A GPU-accelerated 3D disk-space visualizer / light file manager (fsn-style, Jurassic Park themed) for Windows + Linux.

**Architecture:** Three projects — `CleverGirl.Core` (scanner, tree model, layout math; no rendering deps), `CleverGirl.App` (Silk.NET window, OpenGL 3.3 instanced renderer, ImGui HUD, file ops, easter eggs), `CleverGirl.Tests` (xUnit on Core). Scene = platforms (directories) + towers (files, height = log-scaled size on disk) + wires.

**Tech Stack:** .NET 8 (SDK 8.0.423 installed), Silk.NET 2.21 (Windowing/Input/OpenGL), Silk.NET.OpenGL.Extensions.ImGui (ImGui.NET), xUnit.

## Global Constraints

- Target framework `net8.0` for all projects.
- Coordinates use `System.Numerics` (`Vector2/3`, `Matrix4x4`) everywhere, including Core.
- Delete operations ALWAYS go to Recycle Bin / freedesktop Trash — never permanent delete.
- All user-facing easter-egg copy verbatim from the spec (`docs/superpowers/specs/2026-07-19-clevergirl-3d-file-manager-design.md`).
- Linux size-on-disk v1 simplification: logical length rounded up to 4096 when `statx` P/Invoke fails; Windows uses `GetCompressedFileSizeW`.
- OpenGL 3.3 core profile; all towers drawn via one instanced draw call.

---

### Task 0: Solution scaffold

**Files:**
- Create: `CleverGirl.sln`, `src/CleverGirl.Core/CleverGirl.Core.csproj`, `src/CleverGirl.App/CleverGirl.App.csproj`, `tests/CleverGirl.Tests/CleverGirl.Tests.csproj`, `.gitignore`

**Interfaces:** Produces the build skeleton all tasks compile inside.

- [ ] **Step 1:** `dotnet new sln -n CleverGirl`; `dotnet new classlib -o src/CleverGirl.Core -n CleverGirl.Core`; `dotnet new console -o src/CleverGirl.App -n CleverGirl.App`; `dotnet new xunit -o tests/CleverGirl.Tests -n CleverGirl.Tests`; add all to sln; App + Tests reference Core. Delete template `Class1.cs`/`UnitTest1.cs`.
- [ ] **Step 2:** Add packages: App → `Silk.NET.Windowing`, `Silk.NET.Input`, `Silk.NET.OpenGL`, `Silk.NET.OpenGL.Extensions.ImGui` (v2.21.0). Set `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` in App.
- [ ] **Step 3:** `.gitignore` with `bin/`, `obj/`, `*.user`, `.vs/`.
- [ ] **Step 4:** `dotnet build` — expect success. Commit `chore: scaffold solution`.

### Task 1: Core — FsNode + DiskSize

**Files:**
- Create: `src/CleverGirl.Core/FsNode.cs`, `src/CleverGirl.Core/DiskSize.cs`
- Test: `tests/CleverGirl.Tests/DiskSizeTests.cs`

**Interfaces (Produces):**

```csharp
public enum FsNodeKind { File, Directory, Symlink }
public sealed class FsNode {
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public FsNodeKind Kind { get; init; }
    public long SizeOnDisk { get; set; }   // files: own size; dirs: 0
    public long TotalSize { get; set; }    // filled by Scanner.Aggregate
    public int FileCount { get; set; }     // filled by Scanner.Aggregate
    public bool AccessDenied { get; set; }
    public FsNode? Parent { get; set; }
    public List<FsNode> Children { get; } = new();
}
public static class DiskSize {
    public static long RoundToCluster(long logical, int cluster = 4096); // pure, tested
    public static long GetSizeOnDisk(string path, long logicalLength);   // OS-specific, falls back to RoundToCluster
}
```

- [ ] **Step 1:** Failing tests: `RoundToCluster(0)==0`, `RoundToCluster(1)==4096`, `RoundToCluster(4096)==4096`, `RoundToCluster(4097)==8192`; `GetSizeOnDisk` on a real temp file with 5000 bytes returns >= 4096 and >= is multiple of 512.
- [ ] **Step 2:** Run → FAIL (types missing).
- [ ] **Step 3:** Implement. Windows path: P/Invoke `GetCompressedFileSizeW` (kernel32, `\\?\` prefix for long paths); on `INVALID_FILE_SIZE` with error → fallback. Linux: try libc `statx` (mask STATX_BLOCKS, blocks*512); any failure → fallback `RoundToCluster`.
- [ ] **Step 4:** Run tests → PASS. Commit `feat(core): FsNode model and size-on-disk`.

### Task 2: Core — Scanner

**Files:**
- Create: `src/CleverGirl.Core/Scanner.cs`
- Test: `tests/CleverGirl.Tests/ScannerTests.cs`

**Interfaces (Produces):**

```csharp
public sealed record ScanProgress(int Directories, int Files, long Bytes, string CurrentPath, bool Done);
public static class Scanner {
    public static object TreeLock { get; }  // scene rebuild + scanner share this
    public static Task<FsNode> ScanAsync(string rootPath, IProgress<ScanProgress>? progress = null, CancellationToken ct = default);
    public static void Aggregate(FsNode root); // post-order: TotalSize, FileCount
}
```

Design: worker pool (`Environment.ProcessorCount` tasks) draining a `ConcurrentQueue<FsNode>` of directories. Each worker enumerates one directory (`new DirectoryInfo(...).EnumerateFileSystemInfos()` with try/catch → `AccessDenied=true`), builds a local child list (files get `DiskSize.GetSizeOnDisk`; symlinks/reparse points get `Kind=Symlink` and are NOT recursed), then attaches under `lock(TreeLock)` in one shot and enqueues child dirs. Progress reported ~every 200 ms. `Aggregate` is called by consumers whenever they rebuild.

- [ ] **Step 1:** Failing tests using a temp dir fixture (3 nested levels, known file sizes, one symlink if creatable — skip symlink assert if `PlatformNotSupported`): tree shape matches disk; `Aggregate` sums child sizes into `TotalSize` and counts files; scanning a nonexistent path throws `DirectoryNotFoundException`; cancellation stops early.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS. Commit `feat(core): parallel scanner with aggregation`.

### Task 3: Core — Layout engine + ray math

**Files:**
- Create: `src/CleverGirl.Core/Layout.cs`, `src/CleverGirl.Core/RayMath.cs`
- Test: `tests/CleverGirl.Tests/LayoutTests.cs`, `tests/CleverGirl.Tests/RayMathTests.cs`

**Interfaces (Produces):**

```csharp
public readonly record struct TowerInstance(FsNode? File, Vector3 Center, Vector3 Size, bool IsAggregate);
public sealed class LayoutNode {
    public required FsNode Node { get; init; }
    public Vector3 PlatformCenter;             // platform top at y=0.0, box height 0.3
    public Vector2 PlatformSize;               // x = width, y = depth
    public List<TowerInstance> Towers = new();
    public LayoutNode? Parent;
    public List<LayoutNode> Children = new();
    public bool HasUnexpandedChildren;         // beyond MaxDepth
}
public sealed record LayoutOptions(int MaxDepth = 3, int MaxTowersPerPlatform = 64,
    float CellSize = 1.2f, float GapX = 3f, float GapZ = 8f,
    float MinHeight = 0.15f, float HeightPerLog2 = 0.35f);
public static class LayoutEngine {
    public static float TowerHeight(long sizeOnDisk, LayoutOptions o); // MinHeight + HeightPerLog2 * log2(1 + size/1024)
    public static LayoutNode Layout(FsNode focusRoot, LayoutOptions o); // children fan out at +Z
}
public static class RayMath {
    public static bool RayAabb(Vector3 origin, Vector3 dir, Vector3 min, Vector3 max, out float t);
}
```

Layout algorithm: per directory, take top `MaxTowersPerPlatform` files by size (desc) into a `ceil(sqrt(n))`-column grid of `CellSize` cells (tower base 0.9×0.9); remaining files collapse into one `IsAggregate` tower of their summed size. Platform = grid extent + 0.8 margin, min 2.5×2.5. Subtree width = `max(platformWidth, Σ childSubtreeWidths + GapX*(k-1))`; children placed left→right across that span, centered on parent X, at `z = parentZ + parentDepth/2 + GapZ + childDepth/2`. Dirs deeper than `MaxDepth` are not laid out; parent gets `HasUnexpandedChildren=true`.

- [ ] **Step 1:** Failing tests: `TowerHeight` monotone nondecreasing & `>=MinHeight` for sizes {0,1,1K,1M,1G,1T}; sibling platform AABBs (expanded by half of GapX) don't overlap; every tower's XZ footprint inside its platform; top-N selection keeps the N largest and the aggregate tower's size equals the remainder sum; depth cutoff sets `HasUnexpandedChildren`; `RayAabb` hit/miss/inside cases.
- [ ] **Step 2:** FAIL → **Step 3:** implement → **Step 4:** PASS. Commit `feat(core): fsn layout engine and ray-AABB`.

### Task 4: App — window, free-fly camera, infinite grid

**Files:**
- Create: `src/CleverGirl.App/Program.cs`, `App.cs`, `Camera.cs`, `Rendering/ShaderProgram.cs`, `Rendering/GridRenderer.cs`

**Interfaces (Produces):** `App` owns `GL`, `IWindow`, `ImGuiController`, `Camera`; render loop calls `Render(double dt)`. `Camera`: `Position`, `Yaw`, `Pitch`, `View`, `Projection(aspect)`, `Update(dt, input)` (WASD + QE up/down, right-mouse-drag look, scroll = speed multiplier), plus `FlyTo(Vector3 eye, Vector3 target, float seconds)` with smoothstep easing consumed in `Update`.

- [ ] **Step 1:** Window 1600×900 "CleverGirl", GL 3.3 core, dark-teal-black clear (0.01,0.02,0.03), depth test on. `ShaderProgram` = compile/link/uniform helpers.
- [ ] **Step 2:** Infinite grid: fullscreen-ish 400×400 quad at y=0, fragment shader draws minor/major grid lines (`fwidth`-antialiased) in dim cyan `(0.0,0.35,0.4)` fading to black by distance (fog).
- [ ] **Step 3:** Manual verify: `dotnet run --project src/CleverGirl.App` → fly around grid at 60fps. Commit `feat(app): window, camera, grid`.

### Task 5: App — instanced boxes + scene builder (first real render)

**Files:**
- Create: `Rendering/BoxRenderer.cs`, `Rendering/Shaders.cs` (GLSL string consts), `SceneBuilder.cs`, `Scene.cs`

**Interfaces (Produces):**

```csharp
public readonly record struct BoxInstance(Vector3 Center, Vector3 Size, Vector4 Color, float Emissive);
public sealed class Scene {                    // rebuilt under Scanner.TreeLock
    public List<BoxInstance> Boxes;            // platforms + towers
    public List<(Vector3 a, Vector3 b, Vector4 color)> Wires;
    public List<PickTarget> PickTargets;       // struct: Min, Max, LayoutNode, FsNode? file
    public List<LabelInfo> Labels;             // struct: Vector3 worldPos, string text, float importance
    public LayoutNode Root;
}
public static class SceneBuilder {
    public static Scene Build(FsNode focusRoot, LayoutOptions o);
}
```

`BoxRenderer`: unit cube (36 verts), instance VBO (center,size,color,emissive; divisor 1), `glDrawArraysInstanced`. Vertex shader scales+translates; fragment: hemisphere-ish diffuse from above + **emissive edge glow** — in unit-cube local space, `edge = 1 - smoothstep(0.42,0.5, max-of-two-smallest |local.xyz|)` boosts color near edges (fsn neon look). Tower colors: ramp by `size/maxSizeOnLevel` — cyan `(0.1,0.8,0.9)` → amber `(1.0,0.7,0.1)` → red `(1.0,0.2,0.1)` for the hogs; platforms slate `(0.10,0.13,0.18)` with cyan emissive edges; `AccessDenied` platforms red-tinted; aggregate towers gray.

- [ ] **Step 1:** Implement renderer + builder; `App` scans a CLI-arg path (default: current dir) on a background task, rebuilds scene every 0.5 s while scanning (`lock(Scanner.TreeLock)` → `Scanner.Aggregate` → `SceneBuilder.Build`), swaps atomically.
- [ ] **Step 2:** Manual verify on a real folder: platforms/towers appear and grow while scan streams in; big files visibly tallest. Commit `feat(app): instanced towers and platforms from live scan`.

### Task 6: App — wires, labels, picking, tooltips

**Files:**
- Create: `Rendering/WireRenderer.cs`, `Ui/Labels.cs`, `Picking.cs`
- Modify: `App.cs`, `SceneBuilder.cs`

**Interfaces (Produces):** `Picking.Pick(Scene, Camera, Vector2 mousePx, Vector2 viewportPx)` → nearest `PickTarget?` via `RayMath.RayAabb`. Wires: parent platform front-center → child back-center, 3-segment polyline dipping slightly, cyan; **symlink wires green** `(0.2,0.9,0.3)`. Labels drawn with ImGui foreground drawlist at projected positions (folder names always; file names only when camera within 40 units), alpha fades with distance; skip behind-camera.

- [ ] **Step 1:** Implement; hovered target's box brightens (emissive boost via per-frame uniform of hovered index or re-upload single instance) and tooltip shows `name — 1.23 GB (size on disk)`.
- [ ] **Step 2:** Manual verify hover/tooltip correctness near and far. Commit `feat(app): wires, labels, mouse picking`.

### Task 7: App — click-travel, re-root, keys

**Files:**
- Modify: `App.cs`, `Camera.cs`

- [ ] **Step 1:** Single-click platform → `Camera.FlyTo` to a viewpoint 0.6×platformWidth back and 0.35× up from platform center, looking at it (1.2 s smoothstep). Double-click platform → re-root: `SceneBuilder.Build(thatNode,...)` (its subtree becomes the world) and fly to overview. `Backspace` → re-root to parent (if any) ; `Home` → original scan root; `F` → frame current root.
- [ ] **Step 2:** Manual verify travel + re-root + keys. Commit `feat(app): navigation`.

### Task 8: App — HUD, splash, drive picker, open/reveal

**Files:**
- Create: `Ui/Hud.cs`, `Ui/Splash.cs`, `FileOps.cs`
- Modify: `App.cs`

**Interfaces (Produces):** `FileOps.Open(path)`, `FileOps.Reveal(path)`, both `bool` returning + `out string? error`. `Hud.Draw(AppState)` — breadcrumb (clickable path segments → re-root), scan progress bar (dirs/files/GB), selected panel (path, size on disk, file count, Open / Reveal / Delete buttons), controls cheat-sheet.

- [ ] **Step 1:** Splash (shown until a scan starts): dark screen, typewriter-animated **“It's a Unix system… I know this!”**, then drive buttons from `DriveInfo.GetDrives()` (+ text box for a custom path) → picking one starts the scan and toasts **“Hold onto your butts.”** for 4 s.
- [ ] **Step 2:** Open = `Process.Start(new ProcessStartInfo(path){UseShellExecute=true})` (Win) / `xdg-open` (Linux). Reveal = `explorer.exe /select,"path"` / `xdg-open <parentDir>`.
- [ ] **Step 3:** Manual verify: pick drive → butts toast → scan streams; select file → panel shows; Open/Reveal work. Commit `feat(app): HUD, splash, file open/reveal`.

### Task 9: App — delete to trash, Nedry

**Files:**
- Create: `Trash.cs`, `Ui/Nedry.cs`
- Modify: `Ui/Hud.cs`, `FileOps.cs`

**Interfaces (Produces):** `Trash.MoveToTrash(string path, out string? error)` — Windows: `SHFileOperationW` (`FO_DELETE | FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT`, double-null-terminated path); Linux: `gio trash` → fallback manual `~/.local/share/Trash/files` + `.trashinfo`. `Nedry.Show(reason)` / `Nedry.Draw(dt)` modal.

- [ ] **Step 1:** Delete button → ImGui modal “Send to Recycle Bin? *<path>* (size)” Confirm/Cancel. On success: remove node from tree (under `TreeLock`), rebuild scene.
- [ ] **Step 2:** Nedry modal on permission-style failures (`ERROR_ACCESS_DENIED`, UnauthorizedAccess): big **“Ah ah ah! You didn't say the magic word!”**, sub-line “Ah ah ah!” repeating, and a drawlist-animated wagging finger (rounded-rect finger + palm circle, rocking ±20° at 3 Hz). Other failures → plain error modal.
- [ ] **Step 3:** Manual verify: delete a temp file (check it's in Recycle Bin); attempt delete in a protected dir (e.g. `C:\Windows\System32`) → Nedry. Commit `feat(app): trash delete + Nedry warning`.

### Task 10: Easter eggs

**Files:**
- Create: `EasterEggs.cs`, `Ui/Toasts.cs`
- Modify: `App.cs`, `Ui/Hud.cs`

- [ ] **Step 1:** Toast system (bottom-center, fade in/out, queue). Triggers: selecting the volume's largest file → **“Clever girl…”** (once per scan); selecting/hovering a symlink → **“Life finds a way”** (green toast); selecting a recycle-bin dir (`$RECYCLE.BIN`, `.Trash*`, `Trash`) → **“That is one big pile of shit.”**; About window (menu/`F1`): version, credits, **“Spared no expense”**.
- [ ] **Step 2:** Manual verify each trigger. Commit `feat(app): easter eggs`.

### Task 11: Polish — bloom + pulse + fog

**Files:**
- Create: `Rendering/PostFx.cs`
- Modify: `Rendering/Shaders.cs`, `App.cs`

- [ ] **Step 1:** Render scene to RGBA16F FBO → bright-pass (threshold 1.0) → 2× half-res separable gaussian → additive composite. Emissive edges feed the bloom. Selected node pulses (`emissive *= 1 + 0.4 sin(4t)`). Distance fog matching grid fade. Toggle bloom with `B` (and auto-disable if FBO creation fails).
- [ ] **Step 2:** Manual verify look + fps on a large scan; commit `feat(app): bloom and polish`.

### Task 12: README, publish, final verification

**Files:**
- Create: `README.md`

- [ ] **Step 1:** README: screenshot placeholder, controls table, build/run, publish commands (`dotnet publish src/CleverGirl.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true`, same for `linux-x64`), Linux notes (size-on-disk approximation, `gio`), easter-egg checklist (spoiler-tagged).
- [ ] **Step 2:** `dotnet test` all green; publish win-x64; run the published exe on `C:\` scan — verify streaming, fps, delete-to-recycle-bin, Nedry, all eggs reachable. Commit `docs: README + publish config`.
