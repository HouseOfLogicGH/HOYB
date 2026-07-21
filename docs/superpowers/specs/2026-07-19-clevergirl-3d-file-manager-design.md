# CleverGirl — 3D File Manager Design

> **Renamed 2026-07-21:** This project was originally **CleverGirl** and is now
> **Hold Onto Your Bytes (HOYB)**. Namespaces (`CleverGirl.Core` → `HOYB.Core`),
> project folders (`src/CleverGirl.App` → `src/HOYB.App`), the solution
> (`HOYB.sln`), the executable (`HOYB.exe`), and the GitHub repo
> (`HouseOfLogicGH/HOYB`) all use the new name. This historical document is
> otherwise unchanged.

**Date:** 2026-07-19
**Status:** Approved

## Overview

CleverGirl is a 3D disk-space visualizer and light file manager in the style of
fsn (the "It's a Unix system!" file browser from Jurassic Park). The user picks
a drive or folder; CleverGirl scans it and renders the file system as glowing
platforms and towers floating in dark space. Tower height encodes size on disk
(like WizTree, but in 3D).

- **Stack:** C# / .NET 8, Silk.NET (windowing + OpenGL 3.3 core), ImGui.NET for HUD and dialogs.
- **Platforms:** Windows and Linux, self-contained executable, GPU-accelerated.
- **Visual style:** fsn layout with modern polish (emissive edges, bloom, smooth animation).

## Architecture

Three projects in one solution:

### CleverGirl.Core (no rendering dependencies, unit-testable)

- **Scanner** — parallel directory walk using `FileSystemEnumerable` (low-alloc).
  Streams results incrementally via `System.Threading.Channels` so the world
  builds while the scan runs. Size on disk:
  - Windows: `GetCompressedFileSizeW` P/Invoke (real allocation size).
  - Linux: `st_blocks * 512` via `stat`.
  - Fallback: logical file length.
  - Inaccessible directories are marked with an error state; the scan skips and continues.
- **Tree model** — `FsNode`: name, kind (file / directory / symlink / reparse),
  own size, aggregated subtree size, children, error state.
- **Layout engine** — pure math, no GL types. Each directory is a platform;
  its files stand on it as towers in a grid; child directories fan out ahead of
  the parent, connected by wires. Subtree bounding widths prevent overlap.
  **Tower height = log-scaled size on disk** (sizes span ~9 orders of
  magnitude) with a minimum height; a color ramp also encodes size.

### CleverGirl.App

- Silk.NET window + input, OpenGL 3.3 core renderer, ImGui.NET overlay,
  platform file operations, easter-egg triggers.
- **Renderer:** instanced rendering — all towers in one draw call (targets
  hundreds of thousands of nodes at 60 fps). Dark void, subtle ground-fog
  grid, emissive platform/wire edges, simple bloom post-process. Hover and
  selection pulse. In-world billboarded text labels from a font atlas, fading
  with distance.
- **Camera / interaction:**
  - Free-fly: WASD + mouse-look, scroll adjusts speed.
  - Click-to-travel: click a platform → camera auto-flies along the wire to it (fsn style).
  - Double-click re-roots the view on that folder. `Backspace` = fly to parent, `Home` = root.
  - Mouse-ray picking against node AABBs; hover tooltip shows name + size.
- **HUD:** path breadcrumb, scan progress, selected-node panel (full path,
  size on disk, file count) with buttons: Open, Reveal, Delete.

### CleverGirl.Tests

xUnit against Core: scanner correctness on temp directory trees, size
aggregation, layout invariants (no overlapping platforms, monotone
size→height mapping).

## File operations

- **Open:** `ShellExecute` (Windows) / `xdg-open` (Linux).
- **Reveal:** `explorer /select,` (Windows) / open parent via `xdg-open` (Linux).
- **Delete:** always to Recycle Bin (`SHFileOperation` with `FOF_ALLOWUNDO`) /
  freedesktop Trash spec (`~/.local/share/Trash`). Confirmation dialog first.
  Never a permanent delete.

## Error handling

- Inaccessible directories render as red "locked" platforms.
- Permission-denied on any file operation → Nedry popup ("Ah ah ah! You didn't
  say the magic word!") with wagging-finger animation.
- Other operation failures → normal error dialog.

## Easter eggs

| Trigger | Egg |
|---|---|
| Startup splash | "It's a Unix system… I know this!" |
| Starting a scan | "Hold onto your butts." |
| Permission denied | Nedry magic-word popup, wagging finger |
| Selecting the largest file on the volume | "Clever girl…" |
| Symlink/junction (rendered as vine-like wire) | "Life finds a way" |
| About box | "Spared no expense" |
| Inspecting the Recycle Bin | "That is one big pile of shit." |

## Out of scope (v1)

Copy/move/rename, NTFS MFT scanning, multi-select, search. Architecture
leaves room for these later.
