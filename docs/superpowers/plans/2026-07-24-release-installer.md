# GitHub Actions Release + MSI Installer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** On push of a version tag, have GitHub Actions build HOYB, run
its tests, package a Windows MSI installer and a portable zip, and
publish both to a GitHub Release — unsigned, with that limitation stated
plainly in the release notes.

**Architecture:** Two new files: a hand-authored WiX source
(`installer/Product.wxs`) and a GitHub Actions workflow
(`.github/workflows/release.yml`) that publishes the app, builds the MSI
from that source, zips the portable build, and creates the release via
the `gh` CLI.

**Tech Stack:** .NET 8, WiX Toolset 5.0.2 (`dotnet tool`), GitHub Actions
on `windows-latest`, `gh` CLI (preinstalled on GitHub-hosted runners).

## Global Constraints

- Windows only — no Linux packaging in this plan.
- Tags must be plain `vMAJOR.MINOR.PATCH` (e.g. `v1.0.0`) — WiX's
  `Version` doesn't accept semver pre-release suffixes.
- WiX must be pinned to **5.0.2** exactly (both the `wix` tool and the
  `WixToolset.UI.wixext` extension). WiX v7 (the default `dotnet tool
  install --global wix` resolves to today) refuses to run without
  accepting a paid "Open Source Maintenance Fee" EULA — confirmed by
  reproducing `error WIX7015` during design. Do not remove the `--version
  5.0.2` pin.
- `wix extension add` must use the `-g` (global) flag. Without it, WiX
  creates a `.wix/extensions/` cache in the current directory instead of
  the global cache — confirmed by reproducing an untracked `.wix/`
  directory appearing in the repo root during design.
- `wix build` must pass `-arch x64`. Without it, components default to
  32-bit and fail ICE80 validation against the 64-bit
  `ProgramFiles64Folder` — confirmed by reproducing this exact validation
  error during design.
- No code signing, no signing certificate, no self-signed cert. The
  release notes must state the build is unsigned and that Windows
  SmartScreen will warn on first run.
- No automated test suite covers GitHub Actions workflows or WiX
  sources in this repo. Verification is: local reproduction of the WiX
  build/validate steps (fully automatable, no display needed) for Task
  1, and a YAML sanity check plus a **manual, human-triggered** real tag
  push for Task 2 (pushing a tag creates a public GitHub Release — that
  is not something to do without the user's explicit go-ahead, so it is
  called out as a manual step, not something to automate).

---

### Task 1: Add `installer/Product.wxs`

**Files:**
- Create: `installer/Product.wxs`

**Interfaces:**
- Produces: a WiX source file consumed by Task 2's workflow via `wix
  build installer/Product.wxs -d Version=<x> -d PublishDir=<path>`. The
  two preprocessor variables it expects — `$(Version)` and
  `$(PublishDir)` — are the names Task 2 must pass with `-d`.

- [ ] **Step 1: Create the WiX source file**

Create `installer/Product.wxs`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"
     xmlns:ui="http://wixtoolset.org/schemas/v4/wxs/ui">
  <Package Name="Hold Onto Your Bytes"
            Manufacturer="HouseOfLogicGH"
            Version="$(Version)"
            UpgradeCode="4637710F-A915-4988-9399-A9CF4EFB5165"
            Scope="perMachine">

    <MajorUpgrade DowngradeErrorMessage="A newer version of HOYB is already installed." />
    <MediaTemplate EmbedCab="yes" />

    <StandardDirectory Id="ProgramFiles64Folder">
      <Directory Id="INSTALLFOLDER" Name="HOYB">
        <Component Id="AppExe" Guid="*">
          <File Id="HOYBExe" Source="$(PublishDir)/HOYB.exe" KeyPath="yes" />
        </Component>
        <Component Id="Sdl2Dll" Guid="*">
          <File Id="Sdl2DllFile" Source="$(PublishDir)/SDL2.dll" KeyPath="yes" />
        </Component>
        <Component Id="CimguiDll" Guid="*">
          <File Id="CimguiDllFile" Source="$(PublishDir)/cimgui.dll" KeyPath="yes" />
        </Component>
        <Component Id="Glfw3Dll" Guid="*">
          <File Id="Glfw3DllFile" Source="$(PublishDir)/glfw3.dll" KeyPath="yes" />
        </Component>
      </Directory>
    </StandardDirectory>

    <StandardDirectory Id="ProgramMenuFolder">
      <Component Id="StartMenuShortcut" Guid="*">
        <Shortcut Id="AppStartMenuShortcut"
                  Name="Hold Onto Your Bytes"
                  Target="[#HOYBExe]"
                  WorkingDirectory="INSTALLFOLDER" />
        <RemoveFolder Id="CleanUpShortcut" On="uninstall" />
        <RegistryValue Root="HKCU" Key="Software\HouseOfLogicGH\HOYB" Name="installed" Type="integer" Value="1" KeyPath="yes" />
      </Component>
    </StandardDirectory>

    <Feature Id="Main" Title="Hold Onto Your Bytes" Level="1">
      <ComponentRef Id="AppExe" />
      <ComponentRef Id="Sdl2Dll" />
      <ComponentRef Id="CimguiDll" />
      <ComponentRef Id="Glfw3Dll" />
      <ComponentRef Id="StartMenuShortcut" />
    </Feature>

    <ui:WixUI Id="WixUI_Minimal" />
  </Package>
</Wix>
```

- [ ] **Step 2: Produce a real publish output to build against**

Run from the repo root:

```bash
dotnet publish src/HOYB.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -p:Version=1.0.0 -o publish/win-x64
```

Expected: succeeds, and `publish/win-x64/` contains exactly `HOYB.exe`,
`SDL2.dll`, `cimgui.dll`, `glfw3.dll` (no `.pdb` files — `DebugType=none`
removes them). Verify with `ls publish/win-x64`.

- [ ] **Step 3: Install WiX 5.0.2 and the UI extension (if not already installed)**

```bash
dotnet tool install --global wix --version 5.0.2
wix extension add -g WixToolset.UI.wixext/5.0.2
```

If `wix` reports version 5.0.2 is already installed, that's fine —
continue. If a different major version is already installed globally,
uninstall it first (`dotnet tool uninstall --global wix`) then reinstall
at 5.0.2 — do not proceed with any other version, per the Global
Constraints.

- [ ] **Step 4: Build the MSI from the file created in Step 1**

```bash
mkdir -p dist
wix build installer/Product.wxs -arch x64 -ext WixToolset.UI.wixext -d Version=1.0.0 -d PublishDir=publish/win-x64 -o dist/HOYB-Setup.msi
```

Expected: exit code 0, `dist/HOYB-Setup.msi` created (no `.wxs` syntax
errors). If it fails, the error will point at the exact line in
`installer/Product.wxs` — fix and retry. Do not remove `-arch x64` to
work around any error; it is required (see Global Constraints).

- [ ] **Step 5: Validate the MSI**

```bash
wix msi validate dist/HOYB-Setup.msi
```

Expected: exit code 0, with **at most one** warning — `ICE69` about the
Start Menu shortcut referencing a file in a sibling component. That
specific warning is known and accepted (see the design spec). Any other
warning or any error means something is wrong — do not proceed to commit
until only that one expected warning (or none) remains.

- [ ] **Step 6: Clean up local build/test artifacts before committing**

```bash
rm -rf publish dist
```

(`installer/Product.wxs` stays — everything else in this step was
scratch output for verification, not part of the change.)

- [ ] **Step 7: Commit**

```bash
git add installer/Product.wxs
git commit -m "feat: add WiX installer source for HOYB"
```

---

### Task 2: Add the release workflow

**Files:**
- Create: `.github/workflows/release.yml`

**Interfaces:**
- Consumes: `installer/Product.wxs` from Task 1, specifically its two
  expected `-d` variables (`Version`, `PublishDir`).

- [ ] **Step 1: Create the workflow file**

Create `.github/workflows/release.yml`:

```yaml
name: Release

on:
  push:
    tags:
      - 'v*.*.*'

permissions:
  contents: write

jobs:
  release:
    runs-on: windows-latest
    steps:
      - name: Checkout
        uses: actions/checkout@v4

      - name: Setup .NET
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '8.0.x'

      - name: Derive version from tag
        id: version
        shell: bash
        run: |
          version="${GITHUB_REF_NAME#v}"
          echo "version=$version" >> "$GITHUB_OUTPUT"

      - name: Restore
        run: dotnet restore HOYB.sln

      - name: Test
        run: dotnet test tests/HOYB.Tests/HOYB.Tests.csproj -c Release --no-restore

      - name: Publish win-x64
        shell: bash
        run: |
          dotnet publish src/HOYB.App -c Release -r win-x64 --self-contained \
            -p:PublishSingleFile=true -p:DebugType=none \
            -p:Version=${{ steps.version.outputs.version }} \
            -o publish/win-x64

      - name: Install WiX
        shell: bash
        run: |
          dotnet tool install --global wix --version 5.0.2
          wix extension add -g WixToolset.UI.wixext/5.0.2

      - name: Build MSI
        shell: bash
        run: |
          mkdir -p dist
          wix build installer/Product.wxs -arch x64 -ext WixToolset.UI.wixext \
            -d Version=${{ steps.version.outputs.version }} \
            -d PublishDir=publish/win-x64 \
            -o dist/HOYB-Setup.msi

      - name: Zip portable build
        shell: pwsh
        run: Compress-Archive -Path publish/win-x64/* -DestinationPath dist/HOYB-portable-win-x64.zip

      - name: Create GitHub Release
        shell: bash
        env:
          GITHUB_TOKEN: ${{ secrets.GITHUB_TOKEN }}
        run: |
          gh release create "${GITHUB_REF_NAME}" \
            dist/HOYB-Setup.msi \
            dist/HOYB-portable-win-x64.zip \
            --title "HOYB ${GITHUB_REF_NAME}" \
            --notes "This build is unsigned (no code-signing certificate). Windows SmartScreen may show an \"unknown publisher\" warning (\"Windows protected your PC\") the first time you run the installer or HOYB.exe — click **More info → Run anyway** to proceed."
```

- [ ] **Step 2: Sanity-check the YAML**

Run:

```bash
python -c "import yaml, sys; yaml.safe_load(open('.github/workflows/release.yml'))" && echo "YAML OK"
```

(If Python/PyYAML isn't available in the environment, at minimum open
the file and re-read it end-to-end for indentation/quoting correctness —
GitHub Actions YAML is whitespace-sensitive and this workflow has no
other automated check.)

Expected: `YAML OK`, no exception.

- [ ] **Step 3: Commit**

```bash
git add .github/workflows/release.yml
git commit -m "feat: add release workflow that builds and publishes the MSI installer"
```

- [ ] **Step 4: Manual verification — NOT automatable, requires the repo owner**

This step creates a real, publicly-visible GitHub Release and cannot be
done by an agent without explicit human authorization, since it pushes a
git tag and publishes release assets others can see. After this plan's
commits are merged to `main` and pushed to `origin`:

1. Decide on a version number for the first real test, e.g. `v0.1.0`.
2. `git tag v0.1.0 && git push origin v0.1.0`.
3. Watch the workflow run under the repo's **Actions** tab.
4. If it fails, read the failing step's log — the most likely first-run
   surprises are: `wix`/`gh` not resolving on `PATH` (fix: the workflow
   may need `echo "$HOME/.dotnet/tools" >> "$GITHUB_PATH"` added after
   the `dotnet tool install` step if the runner image doesn't already
   put it there), or a `GITHUB_TOKEN` permissions error creating the
   release (fix: confirm the `permissions: contents: write` block is
   present and that the repo doesn't have branch/tag protection blocking
   Actions-created releases).
5. If it succeeds, download both assets from the created Release and
   confirm the MSI actually installs (Start Menu shortcut appears, app
   launches, uninstall via "Apps & features" works) and that the
   portable zip's `HOYB.exe` runs directly after unzipping.
