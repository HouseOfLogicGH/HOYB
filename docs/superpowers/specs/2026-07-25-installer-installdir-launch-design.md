# Installer: Choosable Install Directory + Launch-After-Install — Design

**Date:** 2026-07-25
**Status:** Approved

## Problem

The MSI installer (`installer/Product.wxs`) uses `WixUI_Minimal`, which
has no directory-choice dialog — it silently installs to
`Program Files\HOYB` with no way for the user to pick a different
location. It also has no "installation complete" dialog with a launch
option — the installer just closes when done. Add both: a directory
picker (defaulting to the current path) and a completion screen that
offers to launch the app.

## Design

### Switch to `WixUI_InstallDir`

`installer/Product.wxs`'s `<ui:WixUI Id="WixUI_Minimal" />` becomes
`<ui:WixUI Id="WixUI_InstallDir" />`. This dialog set adds a "Choose
Destination Location" step with a Browse button, between the welcome
screen and the install-confirmation screen.

Binding it to the existing install directory:
```xml
<Property Id="WIXUI_INSTALLDIR" Value="INSTALLFOLDER" />
```
`INSTALLFOLDER` is unchanged — still nested under
`StandardDirectory Id="ProgramFiles64Folder"`, so the dialog opens
pre-filled with `C:\Program Files\HOYB` (the current, unchanged default)
and only writes a different path if the user actually changes it via
Browse.

**Verified:** built and validated this exact property/dialog wiring
against real publish output, then decompiled the resulting MSI — the
`Folder` PathEdit control is `Property="WIXUI_INSTALLDIR"`, confirming
the browse dialog reads/writes the same property that resolves to
`INSTALLFOLDER`.

### Launch-after-install checkbox

Three new pieces in `Product.wxs`, plus the exit dialog's own built-in
checkbox control (part of `WixUI_InstallDir`'s dialog set, not something
we author):

```xml
<Property Id="WixShellExecTarget" Value="[#HOYBExe]" />
<CustomAction Id="LaunchApplication" BinaryRef="Wix4UtilCA_X64" DllEntry="WixShellExec" Impersonate="yes" />

<Property Id="WIXUI_EXITDIALOGOPTIONALCHECKBOX" Value="1" />
<Property Id="WIXUI_EXITDIALOGOPTIONALCHECKBOXTEXT" Value="Launch Hold Onto Your Bytes" />

<UI>
  <Publish Dialog="ExitDialog" Control="Finish" Event="DoAction" Value="LaunchApplication" Condition="WIXUI_EXITDIALOGOPTIONALCHECKBOX = 1 and NOT Installed" />
</UI>
```

- `WixShellExecTarget` / `LaunchApplication`: the standard WiX Util
  extension recipe for launching an arbitrary file via `ShellExecute`
  after install — `BinaryRef="Wix4UtilCA_X64"` is the Util extension's
  64-bit custom-action binary (matches this MSI's `-arch x64`; verified
  by a successful build — a mismatched arch/binary ref would fail at
  build time, not just at validate time).
- `WIXUI_EXITDIALOGOPTIONALCHECKBOX = "1"` sets the checkbox's **default
  state to checked**, per the approved answer to "should Finish launch
  the app by default?". The checkbox control itself (built into the
  `WixUI_InstallDir`/`WixUI_Exit` dialog template) reads and writes this
  same property when the user toggles it.
- `WIXUI_EXITDIALOGOPTIONALCHECKBOXTEXT` is the checkbox's label text —
  setting it is also what makes the (otherwise hidden) checkbox control
  appear at all.
- The `<Publish>` hooks the exit dialog's Finish button: if the checkbox
  is still checked when Finish is clicked (and this isn't a repair/modify
  run — `NOT Installed`), it fires the `LaunchApplication` custom action,
  which `ShellExecute`s `[#HOYBExe]` (the installed exe's actual path,
  resolved from the `File` element's `Id`).

**Verified:** built the MSI with this exact XML and decompiled it — the
`OptionalCheckBox` control shows `CheckBoxValue="1"`,
`Property="WIXUI_EXITDIALOGOPTIONALCHECKBOX"`; the Finish button's
`Publish` row shows `Event="DoAction" Value="LaunchApplication"` with the
exact condition above; `wix msi validate` passed with only the
pre-existing, already-accepted ICE69 warning (unrelated to this change,
present before it too).

### New extension needed in the release workflow

`.github/workflows/release.yml`'s "Install WiX" step needs a second
extension added (pinned to the same 5.0.2, same `-g` global-cache
requirement as the existing `WixToolset.UI.wixext`):

```
wix extension add -g WixToolset.Util.wixext/5.0.2
```

And the "Build MSI" step's `wix build` command needs a second `-ext`
flag: `-ext WixToolset.Util.wixext` (alongside the existing
`-ext WixToolset.UI.wixext`).

### Out of scope

- No license-agreement dialog (no `LICENSE` file exists in the repo, and
  `WixUI_InstallDir` doesn't require one).
- No custom wizard branding (banner/background bitmaps) — default
  `WixUI_InstallDir` appearance.
- No change to the *default* install location — still
  `Program Files\HOYB`; this only makes that default *changeable*.
- No other changes to the release workflow (versioning, publish flags,
  release-asset list, etc. all unchanged).

## Testing

No automated tests — same convention as the rest of the installer work
(`HOYB.Tests` doesn't cover `HOYB.App` or the installer). Verification
during design: `wix build` + `wix msi validate` against real publish
output (both passed, only the known ICE69 warning), plus decompiling the
built MSI to directly inspect the checkbox default, the Finish-button
wiring, and the directory-browse property binding.

The one thing that can't be verified without a human actually running
the installer: whether clicking Browse, picking a different folder,
completing the install, and clicking Finish with the checkbox still
checked actually launches `HOYB.exe` from the *chosen* (non-default)
location. The implementation plan should call this out as a manual
verification step, alongside the already-established manual step of
pushing a real tag to test the full release pipeline.
