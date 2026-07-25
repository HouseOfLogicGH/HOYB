# Installer: Choosable Install Directory + Launch-After-Install Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let the MSI installer's destination folder be changed at
install time (defaulting to the current `Program Files\HOYB`), and offer
to launch the app when installation finishes.

**Architecture:** `installer/Product.wxs` switches dialog sets from
`WixUI_Minimal` to `WixUI_InstallDir` and adds the standard WiX Util
extension "launch after install" recipe. `.github/workflows/release.yml`
gains the matching `WixToolset.Util.wixext` install/reference.

**Tech Stack:** WiX Toolset 5.0.2 (already pinned in the repo),
`WixToolset.UI.wixext` (already used) + `WixToolset.Util.wixext` (new).

## Global Constraints

- WiX extensions stay pinned to **5.0.2** exactly, matching the existing
  `WixToolset.UI.wixext` pin — do not let `WixToolset.Util.wixext`
  resolve to a different version.
- `wix extension add` must use `-g` (global), matching the existing
  convention in this workflow.
- The default install directory does not change — still
  `Program Files\HOYB` (`INSTALLFOLDER` under `ProgramFiles64Folder`,
  unchanged). Only the ability to *change* it is new.
- The launch checkbox defaults to **checked**
  (`WIXUI_EXITDIALOGOPTIONALCHECKBOX = "1"`).
- No license dialog, no custom wizard branding — default
  `WixUI_InstallDir` appearance only.
- No automated test is added — same convention as the rest of the
  installer/workflow files (no test project covers either). Verification
  is: local `wix build` + `wix msi validate` (fully automatable, already
  proven to work in this environment) for the `.wxs` change, and a
  **manual, human-triggered** real tag push for the workflow change
  (creates a public release — not something to automate; see Task 1,
  final step).

---

### Task 1: Switch to `WixUI_InstallDir` and add launch-after-install

**Files:**
- Modify: `installer/Product.wxs`
- Modify: `.github/workflows/release.yml:44-57`

**Interfaces:**
- No new cross-file interfaces beyond what already exists: the workflow
  invokes `wix build installer/Product.wxs ...`, and this task adds one
  more `-ext WixToolset.Util.wixext` flag to that same invocation to
  match the `.wxs`'s new `BinaryRef="Wix4UtilCA_X64"` dependency.

- [ ] **Step 1: Update `installer/Product.wxs`**

Replace the full contents of `installer/Product.wxs` with:

```xml
<?xml version="1.0" encoding="utf-8"?>
<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"
     xmlns:ui="http://wixtoolset.org/schemas/v4/wxs/ui"
     xmlns:util="http://wixtoolset.org/schemas/v4/wxs/util">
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

    <!-- Let the user pick the install directory; WIXUI_INSTALLDIR binds the
         WixUI_InstallDir browse dialog to our INSTALLFOLDER, which already
         defaults to ProgramFiles64Folder\HOYB. -->
    <Property Id="WIXUI_INSTALLDIR" Value="INSTALLFOLDER" />

    <!-- "Launch after install" checkbox on the exit dialog. -->
    <Property Id="WixShellExecTarget" Value="[#HOYBExe]" />
    <CustomAction Id="LaunchApplication" BinaryRef="Wix4UtilCA_X64" DllEntry="WixShellExec" Impersonate="yes" />

    <Property Id="WIXUI_EXITDIALOGOPTIONALCHECKBOX" Value="1" />
    <Property Id="WIXUI_EXITDIALOGOPTIONALCHECKBOXTEXT" Value="Launch Hold Onto Your Bytes" />

    <ui:WixUI Id="WixUI_InstallDir" />

    <UI>
      <Publish Dialog="ExitDialog" Control="Finish" Event="DoAction" Value="LaunchApplication" Condition="WIXUI_EXITDIALOGOPTIONALCHECKBOX = 1 and NOT Installed" />
    </UI>
  </Package>
</Wix>
```

- [ ] **Step 2: Produce a real publish output to build against**

```bash
dotnet publish src/HOYB.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -p:Version=1.0.0 -o publish/win-x64
```

Expected: succeeds, `publish/win-x64/` contains `HOYB.exe`, `SDL2.dll`,
`cimgui.dll`, `glfw3.dll` (no `.pdb` files).

- [ ] **Step 3: Install the `WixToolset.Util.wixext` extension (if not already cached)**

```bash
dotnet tool install --global wix --version 5.0.2
wix extension add -g WixToolset.UI.wixext/5.0.2
wix extension add -g WixToolset.Util.wixext/5.0.2
```

If any of these report the tool/extension already installed at the
correct version, that's fine — continue. Do not install any other
major version.

- [ ] **Step 4: Build the MSI with both extensions**

```bash
mkdir -p dist
wix build installer/Product.wxs -arch x64 -ext WixToolset.UI.wixext -ext WixToolset.Util.wixext -d Version=1.0.0 -d PublishDir=publish/win-x64 -o dist/HOYB-Setup.msi
```

Expected: exit code 0. If `BinaryRef="Wix4UtilCA_X64"` fails to resolve,
that means the Util extension isn't cached/referenced correctly — check
Step 3 ran with `-g` and that `-ext WixToolset.Util.wixext` is present on
this command. Do not change the `BinaryRef` value itself; it's a
verified-correct reference to the Util extension's 64-bit custom action
binary.

- [ ] **Step 5: Validate and inspect the MSI**

```bash
wix msi validate dist/HOYB-Setup.msi
```

Expected: exit code 0, with **at most one** warning — the same
pre-existing `ICE69` about the Start Menu shortcut (unrelated to this
change, already known/accepted).

Then decompile it to confirm the new wiring landed correctly:

```bash
wix msi decompile dist/HOYB-Setup.msi -o dist/decompiled.wxs
grep -n "WIXUI_INSTALLDIR\|WIXUI_EXITDIALOGOPTIONALCHECKBOX\|LaunchApplication" dist/decompiled.wxs
```

Expected output includes, at minimum:
- `<Property Id="WIXUI_INSTALLDIR" Value="INSTALLFOLDER" />`
- `<Property Id="WIXUI_EXITDIALOGOPTIONALCHECKBOX" Value="1" />`
- A `<CustomAction Id="LaunchApplication" .../>` line
- A `<Publish ... Event="DoAction" Value="LaunchApplication" .../>` line

If any of these are missing, something in Step 1's XML didn't compile
through as expected — re-check the source against Step 1 verbatim before
proceeding.

- [ ] **Step 6: Clean up local build/test artifacts before committing**

```bash
rm -rf publish dist
```

(`installer/Product.wxs` stays — everything else in this step was
scratch output for verification.)

- [ ] **Step 7: Update the release workflow**

In `.github/workflows/release.yml`, change (lines 44-48):

```yaml
      - name: Install WiX
        shell: bash
        run: |
          dotnet tool install --global wix --version 5.0.2
          wix extension add -g WixToolset.UI.wixext/5.0.2
```

to:

```yaml
      - name: Install WiX
        shell: bash
        run: |
          dotnet tool install --global wix --version 5.0.2
          wix extension add -g WixToolset.UI.wixext/5.0.2
          wix extension add -g WixToolset.Util.wixext/5.0.2
```

And change (lines 50-57):

```yaml
      - name: Build MSI
        shell: bash
        run: |
          mkdir -p dist
          wix build installer/Product.wxs -arch x64 -ext WixToolset.UI.wixext \
            -d Version=${{ steps.version.outputs.version }} \
            -d PublishDir=publish/win-x64 \
            -o dist/HOYB-Setup.msi
```

to:

```yaml
      - name: Build MSI
        shell: bash
        run: |
          mkdir -p dist
          wix build installer/Product.wxs -arch x64 -ext WixToolset.UI.wixext -ext WixToolset.Util.wixext \
            -d Version=${{ steps.version.outputs.version }} \
            -d PublishDir=publish/win-x64 \
            -o dist/HOYB-Setup.msi
```

- [ ] **Step 8: Sanity-check the updated workflow YAML**

```bash
python -c "import yaml, sys; yaml.safe_load(open('.github/workflows/release.yml'))" && echo "YAML OK"
```

(If Python/PyYAML isn't available, fall back to a careful manual re-read
of the two edited blocks for indentation/quoting correctness.)

Expected: `YAML OK`.

- [ ] **Step 9: Commit**

```bash
git add installer/Product.wxs .github/workflows/release.yml
git commit -m "feat: let installer destination be changed, offer to launch after install"
```

- [ ] **Step 10: Manual verification — NOT automatable, requires the repo owner**

The build/validate/decompile checks above confirm the MSI's tables are
wired correctly, but not that the wizard actually *behaves* right when
run interactively, and the workflow change can't be exercised without a
real tag push (same as every prior change to this workflow). After this
plan's commit is merged to `main` and pushed:

1. Push a new version tag (e.g. `v0.3.0`) and confirm the `Release`
   workflow run succeeds (watch the **Actions** tab) — this is the first
   real test of the added `WixToolset.Util.wixext` step end to end.
2. Download the resulting `HOYB-Setup.msi` and run it. On the "Choose
   Destination Location" screen, confirm it's pre-filled with
   `C:\Program Files\HOYB`. Click Browse, pick a different folder (e.g.
   somewhere on `D:\`), and complete the install.
3. Confirm the app was actually installed to the folder you picked (not
   the default).
4. On the final screen, confirm the "Launch Hold Onto Your Bytes"
   checkbox is checked by default, and that clicking Finish with it
   checked actually launches the app from the *chosen* (non-default)
   install location.
5. Run the installer again (or use "Apps & features") to uninstall, and
   confirm it cleanly removes the app from wherever it was actually
   installed.
