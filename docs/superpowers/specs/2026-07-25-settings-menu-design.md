# In-App Settings Screen (Invert Look X/Y) — Design

**Date:** 2026-07-25
**Status:** Approved

## Problem

`InvertLookX`/`InvertLookY` (added in the config-only invert-mouse-look
feature) can only be changed by hand-editing `config.json` — that
feature's spec explicitly scoped out any in-app UI for it. Add an in-app
settings screen so these two options can be toggled without leaving the
app or finding the config file.

## Design

### `AppConfig` (`src/HOYB.App/Config.cs`)

- `InvertLookX` and `InvertLookY` change from `{ get; init; }` to
  `{ get; set; }`, so the settings UI can mutate the same loaded
  instance that `App.UpdateCamera` already reads from every frame — no
  reload/re-plumb needed for changes to take effect.
- Add an instance method:
  ```csharp
  public void Save()
  {
      string path = ResolvePath();
      string? dir = Path.GetDirectoryName(path);
      if (!string.IsNullOrEmpty(dir))
          Directory.CreateDirectory(dir);
      string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
      File.WriteAllText(path, json);
  }
  ```
  `WriteDefault` (used by `Load()` when the file is missing) can call
  this new `Save()` internally instead of duplicating the
  serialize-and-write logic — `WriteDefault(path, defaults)` becomes
  `defaults.Save()`, since `ResolvePath()` is deterministic and `Save()`
  recomputes the same path `Load()` already resolved.
- `Load()`'s behavior is otherwise unchanged: missing file → defaults +
  write; malformed file → defaults, file left untouched (a save from the
  UI only ever happens after a successful load, so this path is never
  touched by the new code).

### `src/HOYB.App/Ui/Settings.cs` (new file)

Mirrors the existing `Ui/About.cs` pattern (same static-class shape:
`_open` field, `Toggle()`, `Draw(...)`):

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

Each checkbox saves immediately on change (`ImGui.Checkbox` returns
`true` only on the frame the value changes) — no separate Save/Apply
button, matching how `B` (bloom toggle) and `L` (height mode toggle)
already behave elsewhere in the app: toggle it, it's in effect, done.

### Wiring into `App`

- `OnKeyDown`: add `case Key.F2: Ui.Settings.Toggle(); break;` alongside
  the existing `case Key.F1: Ui.About.Toggle(); break;`.
- Render path: add `Ui.Settings.Draw(_config, viewport);` next to the
  existing `Ui.About.Draw(_glRenderer, viewport);` call.
- No change to `UpdateCamera` — it already reads `_config.InvertLookX`/
  `InvertLookY` fresh each frame, so a change made in the settings window
  is live on the very next frame.

### Discoverability

- `Hud.cs`'s one-line help overlay changes from
  `"L: linear/log height   F: frame all   F1: about"` to
  `"L: linear/log height   F: frame all   F1: about   F2: settings"`.
- `README.md`'s Controls table gets a new row, matching the existing
  `F1` row's style:
  `| \`F2\` | settings (invert look X/Y) |`

### Out of scope

- Any settings beyond the two invert flags (sensitivity, keybindings,
  etc.) — `AppConfig` stays exactly as extensible as it already was;
  nothing new is added beyond what's needed here.
- A status-bar button to open Settings — F2 only, per the scope decision
  above.
- Any confirmation/dirty-state UI (e.g. "unsaved changes") — changes are
  auto-saved immediately, so there's never anything unsaved to warn
  about.

## Testing

Manual only, consistent with the rest of `HOYB.App` (no automated test
project covers it): press `F2`, confirm the window opens; toggle each
checkbox and confirm the corresponding look axis inverts immediately
(no relaunch needed); close and reopen the app, and confirm the toggled
values persisted to `config.json` and are reflected as checked/unchecked
on reopening the settings window.
