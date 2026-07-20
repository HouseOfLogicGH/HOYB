# Hold Onto Your Bytes (HOYB)

> "It's a Unix system... I know this!"

A 3D file manager for Windows and Linux in the style of **fsn**, the SGI file
system navigator from Jurassic Park — crossed with WizTree: every file is a
tower whose **height is its size on disk**, every directory is a platform
floating in the void, connected to its parent by luminous wires. GPU-rendered
(OpenGL 3.3, instanced — one draw call for the whole world).

The build output is `HOYB.exe`. (Project folders/namespaces are still named
`CleverGirl` internally — the app was renamed, not the codebase.)

![screenshot](docs/screenshot.png)

## Running

```
dotnet run --project src/CleverGirl.App            # splash + drive picker
dotnet run --project src/CleverGirl.App -- D:\some\folder   # scan straight away
```

The world streams in while the scan runs. Requires .NET 8 and OpenGL 3.3.

## Fast scanning (Windows, NTFS)

On Windows, scanning a whole NTFS drive reads the **Master File Table**
directly, like WizTree — a full `C:\` scan drops from ~65 s (directory walk)
to ~12 s. This needs Administrator rights, so picking a drive root while
un-elevated shows a **"Raptor speed?"** prompt:

- **Relaunch as Administrator** — restarts elevated and MFT-scans immediately.
- **Continue without** — uses the normal parallel directory walk.

Already elevated? The MFT scan runs automatically for NTFS drive roots. Any
MFT failure (odd volume, revoked access) silently falls back to the walk with
a toast explaining why. Scanning a subfolder (not a drive root) always uses
the walk.

## Finding folders (declutter)

A drive has far too many folders to show them all. Per level, CleverGirl
renders the **14 largest subdirectories** as platforms; the rest collapse
into a single dimmed **`+ N folders`** platform. Select it to list the hidden
folders (by size) in the side panel and click one to zoom in. Space hogs stay
visible; the long tail stays reachable in a click or two. The world expands
**2 levels** below the focused folder — double-click any platform to re-root
there and reveal its next two levels.

Each subdirectory carries a chunky **size pillar** whose height is the folder's
*total* size (not just its direct files), so a folder whose space lives deep in
sub-subfolders still towers at a glance. Clicking a pillar selects that folder;
double-clicking enters it.

## Height: linear vs logarithmic

By default tower height is **linear** — proportional to size, scaled so the
largest item in view reaches full height. A 120 GB item visibly dwarfs a 5 GB
one. Press **`L`** to switch to **logarithmic**, which keeps tiny files visible
at the cost of compressing large sizes together. The colour ramp
(cyan → amber → red) follows the same scale.

## Controls

| Input | Action |
|---|---|
| `W A S D` + `Q`/`E` | fly (hold `Shift` for 3×) |
| right-mouse drag | look |
| mouse wheel | fly speed |
| click a platform | auto-travel to it |
| double-click a platform | re-root the world on that directory |
| `Backspace` / `Home` | up one level / back to scan root |
| `F` | frame everything |
| `B` | toggle bloom |
| `F1` | about box |

Selecting a file or folder opens the side panel: **Open**, **Reveal in
Explorer**, and **Delete** (always to the Recycle Bin / Trash, with
confirmation — never permanent).

## Building for release

```
dotnet publish src/CleverGirl.App -c Release -r win-x64  --self-contained -p:PublishSingleFile=true
dotnet publish src/CleverGirl.App -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true
```

Output lands in `src/CleverGirl.App/bin/Release/net8.0/<rid>/publish/`.

### Linux notes

- Size on disk uses `statx` (`st_blocks`); if unavailable it falls back to
  logical size rounded to 4 KiB clusters.
- Delete uses `gio trash` when present, otherwise the freedesktop Trash spec.
- Needs X11/Wayland with OpenGL 3.3 (GLFW).

## Architecture

- `src/CleverGirl.Core` — scanner (parallel directory walk, streams while
  scanning), tree model, fsn layout engine, ray math. No rendering
  dependencies; covered by `tests/CleverGirl.Tests`.
- `src/CleverGirl.App` — Silk.NET window + OpenGL renderer (instanced boxes,
  wires, infinite grid, HDR bloom), ImGui HUD, file operations, easter eggs.

## Easter eggs (spoilers)

<details>
<summary>Dr. Grant, my dear Dr. Sattler... welcome to Jurassic Park.</summary>

- Startup splash: *"It's a Unix system... I know this!"*
- Starting a scan: *"Hold onto your butts."*
- Permission denied: Nedry. *"Ah ah ah! You didn't say the magic word!"*
- Selecting the largest file of the scan: *"Clever girl..."*
- Selecting a symlink or junction: *"Life finds a way"*
- Selecting a Recycle Bin / Trash folder: *"That is one big pile of shit."*
- The About box spared no expense.

</details>
