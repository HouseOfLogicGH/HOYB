# Invert Horizontal Mouse-Look (Config File Only) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let a user invert the horizontal (yaw) mouse-look axis via a
per-user JSON config file, with no in-app UI for the setting.

**Architecture:** A new `AppConfig` type in `HOYB.App` resolves a per-user
config path (`%APPDATA%\HOYB\config.json` on Windows,
`$XDG_CONFIG_HOME/hoyb/config.json` / `~/.config/hoyb/config.json` on
Linux), loads it once at `App` startup, and writes a default file if none
exists. `App.UpdateCamera` flips `_lookDelta.X` before it reaches `Camera`
when the setting is enabled.

**Tech Stack:** .NET 8, `System.Text.Json` (part of the shared framework —
no new package reference needed).

## Global Constraints

- Config file only — no keybinding, HUD panel, or toast for this setting
  (per spec: `docs/superpowers/specs/2026-07-23-invert-mouse-look-design.md`).
- Config is read once at startup; no hot-reload while running.
- A missing config file gets a default one written (so the setting is
  discoverable without a UI); a malformed file falls back to defaults
  without overwriting the broken file.
- No automated test is added. `HOYB.Tests` only covers `HOYB.Core`; this
  feature lives entirely in `HOYB.App`, at the same OS-boundary layer as
  `Trash.cs` / `FileOps.cs`, which are likewise untested by convention.
  Verification is manual (see Task 1, final step).

---

### Task 1: Add `AppConfig` and wire horizontal-invert into the camera input path

**Files:**
- Create: `src/HOYB.App/Config.cs`
- Modify: `src/HOYB.App/App.cs:25` (new field next to `_camera`)
- Modify: `src/HOYB.App/App.cs:232-256` (constructor: load config)
- Modify: `src/HOYB.App/App.cs:571-600` (`UpdateCamera`: apply inversion)

**Interfaces:**
- Produces: `HOYB.App.AppConfig` — `public bool InvertLookX { get; init; }`
  (default `false`), `public static AppConfig Load()`.
- Consumes (from existing code): `App._lookDelta` (`System.Numerics.Vector2`,
  declared at `App.cs:215`), `App._camera` (`Camera`, `App.cs:25`).

- [ ] **Step 1: Create `AppConfig` with path resolution, load, and default-write logic**

Create `src/HOYB.App/Config.cs`:

```csharp
using System.Text.Json;

namespace HOYB.App;

public sealed class AppConfig
{
    public bool InvertLookX { get; init; } = false;

    public static AppConfig Load()
    {
        string path = ResolvePath();
        try
        {
            if (!File.Exists(path))
            {
                var defaults = new AppConfig();
                WriteDefault(path, defaults);
                return defaults;
            }

            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppConfig>(json) ?? new AppConfig();
        }
        catch
        {
            // Malformed file, permission error, etc. — fall back to
            // defaults rather than crashing startup or clobbering a file
            // the user might be mid-editing.
            return new AppConfig();
        }
    }

    private static string ResolvePath()
    {
        if (OperatingSystem.IsWindows())
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "HOYB", "config.json");
        }

        string configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(configHome, "hoyb", "config.json");
    }

    private static void WriteDefault(string path, AppConfig defaults)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string json = JsonSerializer.Serialize(defaults, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }
}
```

- [ ] **Step 2: Build to confirm the new file compiles**

Run: `dotnet build src/HOYB.App/HOYB.App.csproj`
Expected: `Build succeeded.`

- [ ] **Step 3: Load the config once at `App` startup**

In `src/HOYB.App/App.cs`, add a field next to `_camera` (around line 25):

```csharp
    private readonly Camera _camera = new();
    private readonly AppConfig _config;
```

In the constructor (`App.cs:232-256`), assign it as the first statement
in the body:

```csharp
    public App(string? scanPath, bool smokeTest = false)
    {
        _config = AppConfig.Load();
        _initialScanPath = scanPath;
        _smokeTest = smokeTest;
```

(the rest of the constructor body — `if (smokeTest && ...)` through the
closing brace — stays exactly as-is.)

- [ ] **Step 4: Apply the inversion in `UpdateCamera`**

In `src/HOYB.App/App.cs`, `UpdateCamera` (around lines 577-582), change:

```csharp
        // right-mouse drag = look
        var pos = new Vector2(mouse.Position.X, mouse.Position.Y);
        _lookDelta = mouse.IsButtonPressed(MouseButton.Right) && !io.WantCaptureMouse
            ? pos - _lastMousePos
            : Vector2.Zero;
        _lastMousePos = pos;
```

to:

```csharp
        // right-mouse drag = look
        var pos = new Vector2(mouse.Position.X, mouse.Position.Y);
        _lookDelta = mouse.IsButtonPressed(MouseButton.Right) && !io.WantCaptureMouse
            ? pos - _lastMousePos
            : Vector2.Zero;
        _lastMousePos = pos;
        if (_config.InvertLookX)
            _lookDelta.X = -_lookDelta.X;
```

- [ ] **Step 5: Build to confirm everything compiles**

Run: `dotnet build src/HOYB.App/HOYB.App.csproj`
Expected: `Build succeeded.`

- [ ] **Step 6: Commit**

```bash
git add src/HOYB.App/Config.cs src/HOYB.App/App.cs
git commit -m "feat: add config-only horizontal mouse-look invert"
```

- [ ] **Step 7: Manual verification (perform yourself — not automatable, no display in this environment)**

1. Delete/rename any existing config at `%APPDATA%\HOYB\config.json`
   (Windows) or `~/.config/hoyb/config.json` (Linux), if present.
2. Run `dotnet run --project src/HOYB.App`, then exit.
3. Confirm the config file now exists and contains
   `{"InvertLookX": false}` (formatted).
4. Edit it to `{"InvertLookX": true}`, relaunch, right-mouse-drag left and
   right, and confirm the horizontal look direction is now the opposite
   of before.
5. Replace the file's contents with invalid JSON (e.g. `not json`),
   relaunch, and confirm the app starts normally (falls back to
   `InvertLookX: false`) instead of crashing.
