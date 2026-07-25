# Suppress the Extra Console Window — Design

**Date:** 2026-07-25
**Status:** Approved

## Problem

Launching `HOYB.exe` (via double-click, the Start Menu shortcut, or the
installer's new launch-after-install checkbox) opens an extra command
window alongside the app's own GPU-rendered window.

## Root Cause

`src/HOYB.App/HOYB.App.csproj:15` sets `<OutputType>Exe</OutputType>`,
which has been in place since this file was created (confirmed via
`git log -p` — never changed). On Windows, `OutputType=Exe` builds a
**console-subsystem** executable. Whenever such an executable starts
without an already-attached console (double-click, a shortcut,
`ShellExecute`), Windows allocates one — visible as a `conhost.exe`
window hosting the process's stdio.

This isn't a regression introduced by the recent installer work; it's
been true since the project's start. It's only now visible/reported
because the installer's launch-after-install feature is a new way of
starting the app that highlighted it.

**Confirmed experimentally** (not just reasoned about): launched the
current build detached (mimicking a double-click/`ShellExecute`, not
inheriting a console) and observed a `conhost.exe` child process spawn
alongside `HOYB.exe`.

## Fix

Change `OutputType` to `WinExe`:

```xml
<OutputType>WinExe</OutputType>
```

This builds a **Windows-subsystem** executable — Windows does not
auto-allocate a console for it when launched without one.

**Confirmed experimentally**, not assumed:
- Built a `WinExe` variant and launched it the same detached way — no
  `conhost.exe` child spawned.
- Ran the same `WinExe` build's `--smoke-test` flag directly from an
  existing terminal and confirmed its `Console.WriteLine` output (GL
  info, fps, framebuffer dump path) still printed correctly — a
  `WinExe` process still writes to a console it inherits from its
  parent; it just doesn't create a new one when there's nothing to
  inherit.

This means `Program.cs`'s existing headless diagnostic paths
(`--trash-test`, `--mft-test`, `--smoke-test`) are unaffected when run
as intended — from a terminal, by a developer. They simply produce no
visible output if someone were to double-click the exe with one of
those flags somehow, which isn't how they're used today (they're always
invoked via `dotnet run -- --flag` or a published exe from a shell).

## Scope

- One line, one file: `src/HOYB.App/HOYB.App.csproj`.
- Windows-only in effect — `OutputType`'s console/GUI subsystem
  distinction is a Windows PE-header concept; it has no effect on the
  Linux build (`dotnet publish -r linux-x64`), which was already
  console-free in the relevant sense (no Windows subsystem to speak of).
- No change to `Program.cs`, the installer, or the release workflow.

## Testing

No automated test — this is a Windows-process-launch characteristic, not
something `HOYB.Core`'s test suite (or any suite in this repo) covers.
Verification already happened experimentally during design (see Root
Cause and Fix sections above — both the bug and the fix were reproduced,
not assumed). Manual re-confirmation after the change lands: run
`dotnet publish` for `win-x64`, double-click the resulting `HOYB.exe`,
and confirm only the app's own window appears — no console window.
