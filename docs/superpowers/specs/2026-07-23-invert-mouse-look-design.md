# Invert Mouse-Look Axes (Config File Only) — Design

**Date:** 2026-07-23
**Status:** Approved

> **Amended 2026-07-23:** Originally scoped to horizontal-only (see
> clarifying-question history); extended same-day to add an independent
> vertical invert (`InvertLookY`), mirroring `InvertLookX` exactly. All
> other decisions (config-only, no hot-reload, default-write-on-missing,
> no automated tests) are unchanged.
>
> **Amended again 2026-07-23:** `InvertLookX` now defaults to `true` (the
> user wants inverted horizontal look out of the box, matching the
> original complaint that the un-inverted axis "seems strange"). This is
> the one place this feature is *not* inert-by-default for existing
> installs — a fresh `config.json` now writes `InvertLookX: true`.
> `InvertLookY` is unaffected and still defaults to `false`.
>
> **Amended 2026-07-25:** Defaults swapped again — `InvertLookX` now
> defaults to `false` and `InvertLookY` now defaults to `true`. A fresh
> `config.json` writes `{"InvertLookX": false, "InvertLookY": true}`.
> Made alongside the in-app settings screen (see
> `2026-07-25-settings-menu-design.md`), which is now how most users will
> discover and change these flags rather than hand-editing the file.

## Problem

Right-mouse-drag camera look can feel backwards on either axis depending
on the user. There's currently no way to flip either short of editing
`Camera.cs`. Add persisted settings to invert horizontal (yaw) and/or
vertical (pitch) look, independently — deliberately config-file-only,
with no in-app UI control.

## Design

### `AppConfig` (`src/HOYB.App/Config.cs`)

A small settings type:

```csharp
public sealed class AppConfig
{
    public bool InvertLookX { get; init; } = true;
    public bool InvertLookY { get; init; } = false;
}
```

`AppConfig.Load()` resolves a per-user config path and reads it via
`System.Text.Json`:

- **Windows:** `%APPDATA%\HOYB\config.json`
- **Linux:** `$XDG_CONFIG_HOME/hoyb/config.json`, falling back to
  `~/.config/hoyb/config.json` when `XDG_CONFIG_HOME` is unset.

Behavior:

- **File missing** → return defaults, and **write a default
  `config.json`** to that path (creating the directory if needed). Since
  there's no in-app UI for this setting, writing the default file is what
  makes the setting discoverable at all.
- **File present but malformed / unreadable** → log nothing user-visible
  (no toast — this is explicitly a headless, file-only feature), return
  defaults, and leave the broken file untouched (don't overwrite something
  the user might be mid-editing).
- Any I/O error resolving/creating the config directory is caught and
  treated the same as "file missing but couldn't write default" — fall
  back to defaults, don't crash startup over a settings file.

### Wiring into `App`

- `App` calls `AppConfig.Load()` once, in the constructor, and stores the
  result in a `_config` field.
- In `App.UpdateCamera`, after computing `_lookDelta` from the right-mouse
  drag, negate `_lookDelta.X` when `_config.InvertLookX` is true, and
  negate `_lookDelta.Y` when `_config.InvertLookY` is true — independently,
  before `_lookDelta` is passed into `_camera.Update`. `Camera` itself is
  unchanged; the inversion lives at the input-mapping layer, not in the
  camera math.
- Config is read once at startup. Changing the file requires relaunching
  the app to take effect — no file-watcher / hot-reload.

### Explicitly out of scope

- Any in-app settings UI, menu, or keybinding for either flag.
- Hot-reloading the config file while running.
- Any other camera settings (sensitivity, etc.) — `AppConfig` is trivially
  extensible later, but nothing beyond `InvertLookX` / `InvertLookY` is
  added now.

## Testing

Manual only: edit `config.json`, relaunch, confirm horizontal and/or
vertical look direction flips independently (each flag testable on its
own); confirm a missing file gets a default one written; confirm a
corrupted file falls back to defaults without crashing. No automated test
is added — `HOYB.Tests` only covers `HOYB.Core`, and this feature lives
entirely in `HOYB.App` at the same OS-boundary layer as `Trash.cs` /
`FileOps.cs`, which are likewise untested by convention.
