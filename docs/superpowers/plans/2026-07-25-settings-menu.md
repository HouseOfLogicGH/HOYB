# In-App Settings Screen (Invert Look X/Y) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let `InvertLookX`/`InvertLookY` be toggled from an in-app
settings window (opened with `F2`), auto-saving to `config.json`
immediately on change, instead of only being editable by hand.

**Architecture:** `AppConfig` gains a public `Save()` method and mutable
setters on the two flags it already has. A new `Ui/Settings.cs`, built on
the exact same static-class pattern as the existing `Ui/About.cs`, draws
two checkboxes bound directly to the loaded `AppConfig` instance that
`App` already holds and that `UpdateCamera` already reads every frame.

**Tech Stack:** .NET 8, ImGui.NET (already in use throughout `HOYB.App`).

## Global Constraints

- No new settings beyond the two invert flags — don't add sensitivity,
  keybinding remap, or any other option.
- No Save/Apply button — every checkbox change saves immediately
  (`ImGui.Checkbox` returns `true` only on the frame it changes).
- No status-bar button — `F2` is the only entry point.
- No automated test is added — `HOYB.Tests` only covers `HOYB.Core`;
  `Config.cs` and everything under `Ui/` live in `HOYB.App`, which has no
  test project referencing it. Verification is manual (see Task 2, final
  step).

---

### Task 1: Make `AppConfig` mutable and add `Save()`

**Files:**
- Modify: `src/HOYB.App/Config.cs` (whole file — small enough to replace
  entirely rather than patch piecemeal)

**Interfaces:**
- Produces: `AppConfig.InvertLookX` / `InvertLookY` become `{ get; set; }`
  (were `{ get; init; }`). Produces `public void Save()` — callable on
  any loaded `AppConfig` instance; re-resolves the same path `Load()`
  uses and writes the instance's current state as JSON.
- Consumes (from existing code, must keep working unchanged):
  `AppConfig.Load()` signature and return type; `App._config` field type
  (`AppConfig`) — no change to how `App` constructs/holds it.

- [ ] **Step 1: Replace `Config.cs` with the mutable + `Save()` version**

Replace the full contents of `src/HOYB.App/Config.cs` with:

```csharp
using System.Text.Json;

namespace HOYB.App;

public sealed class AppConfig
{
    public bool InvertLookX { get; set; } = true;
    public bool InvertLookY { get; set; } = false;

    public static AppConfig Load()
    {
        string path = ResolvePath();
        try
        {
            if (!File.Exists(path))
            {
                var defaults = new AppConfig();
                defaults.Save();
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

    public void Save()
    {
        string path = ResolvePath();
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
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
}
```

(This removes the old private `WriteDefault(path, defaults)` method —
its logic is now the public `Save()`, called as `defaults.Save()` from
`Load()`.)

- [ ] **Step 2: Build to confirm it compiles**

Run: `dotnet build src/HOYB.App/HOYB.App.csproj`
Expected: `Build succeeded.` (This also confirms nothing else in the
codebase depended on the old `init`-only setters or the removed
`WriteDefault` method — `App.cs` only calls `AppConfig.Load()` and reads
the two properties, never constructs `AppConfig` with an object
initializer that would need updating.)

- [ ] **Step 3: Commit**

```bash
git add src/HOYB.App/Config.cs
git commit -m "feat: make AppConfig mutable and add Save() for in-app settings"
```

---

### Task 2: Add the Settings window and wire it in

**Files:**
- Create: `src/HOYB.App/Ui/Settings.cs`
- Modify: `src/HOYB.App/App.cs:479-481` (add `F2` case in `OnKeyDown`)
- Modify: `src/HOYB.App/App.cs:647` (draw call)
- Modify: `src/HOYB.App/Ui/Hud.cs:144` (help line)
- Modify: `README.md:75` (Controls table)

**Interfaces:**
- Consumes: `AppConfig` from Task 1 (`InvertLookX`/`InvertLookY` setters,
  `Save()`).
- Produces: `HOYB.App.Ui.Settings.Toggle()` (no args) and
  `HOYB.App.Ui.Settings.Draw(AppConfig config, Vector2 viewport)` — same
  shape as `Ui.About.Toggle()` / `Ui.About.Draw(string, Vector2)` one file
  over, for anyone reading both side by side.

- [ ] **Step 1: Create the Settings window**

Create `src/HOYB.App/Ui/Settings.cs`:

```csharp
using System.Numerics;
using ImGuiNET;

namespace HOYB.App.Ui;

public static class Settings
{
    private static bool _open;

    public static void Toggle() => _open = !_open;

    public static void Draw(AppConfig config, Vector2 viewport)
    {
        if (!_open) return;

        ImGui.SetNextWindowPos(viewport / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(320, 0));
        if (ImGui.Begin("Settings", ref _open, ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse))
        {
            bool invertX = config.InvertLookX;
            if (ImGui.Checkbox("Invert horizontal look (X)", ref invertX))
            {
                config.InvertLookX = invertX;
                config.Save();
            }

            bool invertY = config.InvertLookY;
            if (ImGui.Checkbox("Invert vertical look (Y)", ref invertY))
            {
                config.InvertLookY = invertY;
                config.Save();
            }
        }
        ImGui.End();
    }
}
```

- [ ] **Step 2: Add the `F2` keybinding**

In `src/HOYB.App/App.cs`, `OnKeyDown` (currently lines 462-489), change:

```csharp
            case Key.F1:
                Ui.About.Toggle();
                break;
```

to:

```csharp
            case Key.F1:
                Ui.About.Toggle();
                break;
            case Key.F2:
                Ui.Settings.Toggle();
                break;
```

- [ ] **Step 3: Draw the Settings window**

In `src/HOYB.App/App.cs`, around line 647, change:

```csharp
        DrawElevationPrompt(viewportSize);
        Ui.About.Draw(_glRenderer, viewportSize);
        Ui.Toasts.Draw(dt, viewportSize);
```

to:

```csharp
        DrawElevationPrompt(viewportSize);
        Ui.About.Draw(_glRenderer, viewportSize);
        Ui.Settings.Draw(_config, viewportSize);
        Ui.Toasts.Draw(dt, viewportSize);
```

- [ ] **Step 4: Add it to the on-screen help line**

In `src/HOYB.App/Ui/Hud.cs`, line 144, change:

```csharp
        ImGui.TextDisabled("L: linear/log height   F: frame all   F1: about");
```

to:

```csharp
        ImGui.TextDisabled("L: linear/log height   F: frame all   F1: about   F2: settings");
```

- [ ] **Step 5: Add it to the README Controls table**

In `README.md`, after the `F1` row (line 75:
`| \`F1\` | about box |`), add:

```markdown
| `F2` | settings (invert look X/Y) |
```

- [ ] **Step 6: Build to confirm it compiles**

Run: `dotnet build src/HOYB.App/HOYB.App.csproj`
Expected: `Build succeeded.`

- [ ] **Step 7: Commit**

```bash
git add src/HOYB.App/Ui/Settings.cs src/HOYB.App/App.cs src/HOYB.App/Ui/Hud.cs README.md
git commit -m "feat: add in-app settings screen for invert look X/Y (F2)"
```

- [ ] **Step 8: Manual verification (perform yourself — not automatable without driving mouse/keyboard input)**

1. Delete/rename any existing `config.json` (`%APPDATA%\HOYB\config.json`
   on Windows) so you start from defaults.
2. Run `dotnet run --project src/HOYB.App`, scan any folder, press `F2`.
   Confirm a "Settings" window opens with two checkboxes, and that
   "Invert horizontal look (X)" starts checked (default `true`) while
   "Invert vertical look (Y)" starts unchecked (default `false`).
3. Toggle "Invert vertical look (Y)" on. Right-mouse-drag up/down and
   confirm the vertical look direction is now inverted immediately, with
   no relaunch needed.
4. Close the app, reopen `config.json`, and confirm `InvertLookY` is now
   `true` in the file.
5. Relaunch the app, press `F2` again, and confirm the checkbox for Y
   shows checked (state persisted and reflected in the UI on reopen).
6. Confirm the on-screen help line at the bottom-left now includes
   `F2: settings`.
