# GitHub Actions Release + MSI Installer — Design

**Date:** 2026-07-24
**Status:** Approved

## Problem

There's no automated way to produce a distributable build of HOYB. Today,
getting a runnable copy means cloning the repo and running `dotnet
publish` by hand (per the README). Add a GitHub Actions workflow that,
on a version tag push, builds the app, packages a proper Windows
installer, and publishes both to a GitHub Release — with the known
limitation that neither artifact will be code-signed, since there's no
signing certificate.

## Design

### Scope

Windows only. "Installer" maps most naturally to a Windows MSI; Linux
users of this project would more typically build from source or grab a
self-contained publish tarball, which is out of scope for this change.

### Trigger

The workflow (`.github/workflows/release.yml`) runs on push of a tag
matching `v*.*.*` (e.g. `v1.0.0`). **Tags must be plain
`vMAJOR.MINOR.PATCH`** — no pre-release suffixes like `-beta` or `-rc1` —
because the WiX `Package/@Version` attribute doesn't accept semver
pre-release syntax; only a dotted numeric version.

### Workflow steps (`windows-latest` runner)

1. Checkout, `actions/setup-dotnet@v4` with `dotnet-version: '8.0.x'`.
2. Derive the release version from the tag by stripping the leading `v`
   (`v1.2.3` → `1.2.3`).
3. `dotnet restore HOYB.sln`.
4. `dotnet test tests/HOYB.Tests/HOYB.Tests.csproj -c Release --no-restore`
   — gates the release on the existing 44 tests passing. If this fails,
   the workflow stops; no release is created.
5. `dotnet publish src/HOYB.App -c Release -r win-x64 --self-contained
   -p:PublishSingleFile=true -p:DebugType=none -p:Version=<derived> -o
   publish/win-x64`.
   - `-p:DebugType=none` drops `HOYB.pdb` / `HOYB.Core.pdb` from the
     output — verified they're the only files removed; the app still
     runs correctly without them.
   - **Verified:** despite `PublishSingleFile=true`, the publish output
     is *not* just one file. Three native libraries Silk.NET can't embed
     land alongside `HOYB.exe`: `SDL2.dll`, `cimgui.dll`, `glfw3.dll`. All
     four files must ship in both the installer and the portable zip.
   - **Verified:** `-p:Version=1.2.3` correctly stamps the exe's
     FileVersion (`1.2.3.0`) and ProductVersion.
6. Install WiX, pinned to a version that doesn't require accepting a
   license gate (see "WiX version" below):
   ```
   dotnet tool install --global wix --version 5.0.2
   wix extension add -g WixToolset.UI.wixext/5.0.2
   ```
   The `-g` (global) flag on `extension add` is required — without it,
   WiX creates a `.wix/extensions/` cache in the current working
   directory instead of the global tool cache (confirmed by reproducing
   it: an untracked `.wix/` directory appeared in the repo root when this
   flag was omitted). On a CI runner this would just be discarded with
   the workspace, but using `-g` keeps behavior consistent with a
   developer running the same commands locally in the repo.
7. Build the MSI:
   ```
   wix build installer/Product.wxs -arch x64 -ext WixToolset.UI.wixext ^
     -d Version=<derived> -d PublishDir=publish/win-x64 ^
     -o dist/HOYB-Setup.msi
   ```
   `-arch x64` is required — without it, WiX defaults components to
   32-bit, which fails ICE80 validation ("32BitComponent uses
   64BitDirectory") because `ProgramFiles64Folder` is a 64-bit directory.
   Verified this exact failure and the fix by round-tripping through
   `wix msi validate`.
8. Zip the portable build: `Compress-Archive -Path publish/win-x64/* -DestinationPath dist/HOYB-portable-win-x64.zip` (PowerShell step).
9. Create the release:
   ```
   gh release create "<tag>" dist/HOYB-Setup.msi dist/HOYB-portable-win-x64.zip \
     --title "HOYB <tag>" \
     --notes "<signing-disclaimer text — see below>"
   ```
   Uses the default `GITHUB_TOKEN` (needs `permissions: contents: write`
   on the workflow) — no additional secrets.

### `installer/Product.wxs`

Hand-authored WiX v5 source, **built and ICE-validated against a real
publish output** during design (not just written from memory of WiX
syntax):

- `Package` with `Name="Hold Onto Your Bytes"`, `Manufacturer="HouseOfLogicGH"`,
  `Version="$(Version)"`, `UpgradeCode="4637710F-A915-4988-9399-A9CF4EFB5165"`
  (generated once; permanent — this is what lets a future version tag
  upgrade an existing install in place instead of installing side by
  side), `Scope="perMachine"`.
- `MajorUpgrade` with a downgrade-blocking error message.
- Four `File` elements (the exe + three native DLLs) inside one
  `INSTALLFOLDER` directory under `ProgramFiles64Folder`, each in its own
  `Component` with `Guid="*"` (WiX auto-generates a stable GUID from the
  component ID).
- A Start Menu shortcut (`ProgramMenuFolder`) targeting `[#HOYBExe]`, with
  an `HKCU` registry value as its component's `KeyPath` (the standard
  WiX pattern for a shortcut-only component) and `RemoveFolder
  On="uninstall"` for cleanup.
- One `Feature` referencing all five components.
- `WixUI_Minimal` (via the `WixToolset.UI.wixext` extension) — a plain
  progress/finish wizard. No license dialog, since the repo has no
  `LICENSE` file.

**Known, accepted validation warning:** `wix msi validate` reports one
ICE69 warning — the Start Menu shortcut's target file lives in a
different component than the shortcut itself. This is a common,
non-blocking WiX pattern (both components are in the same single
feature, so they always install/uninstall together — there's no
dangling-reference risk in practice) and was left as-is after
confirming it doesn't affect install behavior.

### WiX version

**Pinned to 5.0.2.** WiX v7 (what `dotnet tool install --global wix`
resolves to today) refuses to run at all until you accept its "Open
Source Maintenance Fee" EULA (`wix.exe : error WIX7015`). Reproduced this
directly. Rather than have the workflow silently auto-accept an EULA
with fee implications on every CI run, pin to v5.0.2, which has no such
requirement and was verified end-to-end (build + ICE validation, twice —
once with absolute Windows paths, once with the relative forward-slash
paths the actual workflow will use).

### Signing (explicitly out of scope, per the known limitation)

Neither the MSI nor the exe inside it is code-signed — there's no
certificate. Concretely, this means:

- Windows SmartScreen shows an "unknown publisher" warning ("Windows
  protected your PC") the first time a user runs the installer or the
  installed exe.
- There's no workaround short of buying a code-signing certificate — a
  self-signed certificate does **not** suppress SmartScreen.

The release notes (`gh release create --notes`) state this plainly, with
the "More info → Run anyway" instruction, so users aren't caught off
guard.

### Out of scope

- Linux packaging (AppImage, `.deb`, tarball) — Windows only, per the
  scope decision above.
- Code signing of any kind.
- Auto-generated release notes from commit history — the notes are a
  fixed, short disclaimer for now; can be revisited later.
- Any change to the existing `dotnet publish` commands documented in
  `README.md` for manual/local builds.

## Testing

No automated tests are added for the workflow itself (GitHub Actions
workflows aren't unit-testable in this repo's stack). Verification
happened during design by actually running every step's underlying
command against real build output in this environment:

- `dotnet publish` with the exact flags, confirming the file list and
  version stamping.
- WiX 5.0.2 install, extension install, and `wix build` with both an
  absolute-path and a relative-path `PublishDir`, matching what the
  workflow will actually do.
- `wix msi validate` against the built MSI, fixing the real error it
  found (`-arch x64`) and confirming the one remaining warning is benign.
- `Compress-Archive` for the portable zip.

The one thing not verifiable without pushing a real tag is `gh release
create` itself and the end-to-end Actions run (runner-specific
environment, `GITHUB_TOKEN` permissions). The implementation plan should
call this out as the first real-world test of the complete workflow.
