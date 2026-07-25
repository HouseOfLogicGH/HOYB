# Suppress the Extra Console Window Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Stop a `conhost.exe` console window from appearing alongside
`HOYB.exe`'s own window on every launch (double-click, Start Menu
shortcut, installer launch-after-install).

**Architecture:** One-line change to `HOYB.App.csproj`'s `OutputType`.
No code changes.

**Tech Stack:** .NET 8 SDK project properties.

## Global Constraints

- Exactly one line changes: `src/HOYB.App/HOYB.App.csproj`'s
  `OutputType`, from `Exe` to `WinExe`.
- No changes to `Program.cs` or any other file — the headless diagnostic
  flags (`--trash-test`, `--mft-test`, `--smoke-test`) keep working as
  before when run from a terminal; this was already confirmed during
  design (a `WinExe` build's `Console.WriteLine` output still appears
  when run from an existing terminal — it only stops *auto-allocating* a
  new console when launched with none).
- No automated test — this is a Windows process-launch characteristic;
  verification is manual (see the plan's final step) plus the
  already-completed experimental verification recorded in the design
  spec.

---

### Task 1: Change `OutputType` to `WinExe`

**Files:**
- Modify: `src/HOYB.App/HOYB.App.csproj:15`

**Interfaces:**
- None — this is an MSBuild property, not code. No signatures change.

- [ ] **Step 1: Change the property**

In `src/HOYB.App/HOYB.App.csproj`, change:

```xml
    <OutputType>Exe</OutputType>
```

to:

```xml
    <OutputType>WinExe</OutputType>
```

- [ ] **Step 2: Build to confirm it compiles**

Run: `dotnet build src/HOYB.App/HOYB.App.csproj`
Expected: `Build succeeded.`

- [ ] **Step 3: Publish and verify no console window on a detached launch**

```bash
dotnet publish src/HOYB.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o /tmp/hoyb-winexe-verify
```

Then, from PowerShell, launch it detached (mimicking a double-click —
`Start-Process` does not share/inherit the calling console the way a
direct exec does) using the existing `--smoke-test` flag so it
self-terminates instead of needing to be manually closed:

```powershell
$env:CG_SMOKE_SECONDS = "4"
$p = Start-Process -FilePath "C:\path\to\hoyb-winexe-verify\HOYB.exe" -ArgumentList "--smoke-test" -PassThru
Start-Sleep -Milliseconds 1500
$children = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id)"
if ($children) { $children | Select-Object ProcessId,Name } else { Write-Output "NO CHILD PROCESSES" }
Wait-Process -Id $p.Id -Timeout 10 -ErrorAction SilentlyContinue
```

Expected: `NO CHILD PROCESSES` (specifically, no `conhost.exe` listed —
that's the console window process; its absence means no console window
was created).

- [ ] **Step 4: Verify the terminal-driven diagnostic flags still work**

From an existing terminal (not detached), run:

```bash
CG_SMOKE_SECONDS=3 /path/to/hoyb-winexe-verify/HOYB.exe --smoke-test
```

Expected: prints GL renderer info and fps lines to the terminal, same as
before this change — confirming `Console.WriteLine` output still reaches
an inherited console.

- [ ] **Step 5: Clean up verification artifacts**

```bash
rm -rf /tmp/hoyb-winexe-verify src/HOYB.App/bin src/HOYB.Core/bin src/HOYB.App/obj src/HOYB.Core/obj
```

- [ ] **Step 6: Commit**

```bash
git add src/HOYB.App/HOYB.App.csproj
git commit -m "fix: build HOYB.App as a Windows-subsystem exe to stop a console window from appearing on launch"
```

- [ ] **Step 7: Manual verification (perform yourself — the automated checks above already cover the core behavior, but a real double-click is the most direct confirmation)**

1. `dotnet publish src/HOYB.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish-check`
2. Double-click `publish-check/HOYB.exe` in Explorer.
3. Confirm only the app's own window appears — no black command-prompt
   window alongside it.
4. Delete `publish-check/` when done.
