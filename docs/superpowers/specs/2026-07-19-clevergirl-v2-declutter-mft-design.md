# CleverGirl v2 — Declutter + MFT Fast Scan Design

> **Renamed 2026-07-21:** This project was originally **CleverGirl** and is now
> **Hold Onto Your Bytes (HOYB)**. Namespaces (`CleverGirl.Core` → `HOYB.Core`),
> project folders (`src/CleverGirl.App` → `src/HOYB.App`), the solution
> (`HOYB.sln`), the executable (`HOYB.exe`), and the GitHub repo
> (`HouseOfLogicGH/HOYB`) all use the new name. This historical document is
> otherwise unchanged.

**Date:** 2026-07-19
**Status:** Approved

## Problem

1. Scanning a drive produces tens of thousands of flat platform entries
   (every subdirectory to depth 3). Folders are impossible to find.
2. Whole-drive scans use the generic directory walk; WizTree-style NTFS MFT
   reading is orders of magnitude faster.

## A. Hierarchical declutter

- `LayoutOptions` gains `MaxDirsPerLevel` (default **14**); `MaxDepth`
  default drops **3 → 2** (levels below the focused folder).
- Per directory: the `MaxDirsPerLevel` largest subdirectories (by
  `TotalSize`) get platforms as before. The remainder collapses into **one
  aggregate platform** — dimmed slate, labeled `+ N folders`, sized ~3.5×3 —
  placed as the last entry in the children row. Mirrors the existing
  aggregate file tower.
- The aggregate platform is backed by a synthetic `FsNode` (not inserted
  into the real tree). Its `LayoutNode` carries `CollapsedDirs`
  (the hidden `FsNode`s, sorted by size desc).
- Selecting it lists the collapsed folders in the side panel (scrollable,
  `name — size` rows); clicking a row re-roots there. Open/Reveal/Delete
  are hidden for aggregate selections.
- Layout invariants (no overlap, towers inside platforms) must keep holding
  with the extra platform.

## B. NTFS MFT fast scan (Windows only)

### When it runs

`Scanner.Start` dispatches to the MFT path when ALL hold: Windows, path is
a volume root, volume format is NTFS, process is elevated. Any runtime MFT
failure falls back to the directory walk **into the same root node** (the
session object stays valid) and reports the reason via the existing
progress/toast channel.

### Elevation UX

Picking an NTFS drive root while not elevated shows a modal:
**"Relaunch as Administrator (fast MFT scan)"** / **"Continue with normal
scan"**. Relaunch starts `Environment.ProcessPath` with `Verb=runas`
passing the chosen path, then closes this instance. UAC decline → stay
un-elevated, run the normal walk.

### MFT reading (`MftScanner` in Core)

- Open `\\.\C:` (`FILE_SHARE_READ|WRITE`), `DeviceIoControl` with
  `FSCTL_GET_NTFS_VOLUME_DATA` → bytes/cluster, bytes/record, MFT start
  LCN, MFT valid data length.
- Read record 0 ($MFT itself), parse its non-resident `$DATA` runlist to
  get the MFT's cluster extents; stream all records from those extents in
  large sequential reads.
- Per FILE record: verify `FILE` magic, **apply update-sequence fixups**,
  read flags (in-use / directory), sequence, base-record reference.
  - `$FILE_NAME` (0x30): parent FRN + name; prefer Win32/POSIX namespaces,
    skip DOS-only.
  - Unnamed `$DATA` (0x80): resident → content length; non-resident →
    allocated size (correct for compressed/sparse); only from the extent
    whose lowest VCN is 0. Named streams (ADS) ignored in v2.
  - Extension records (base ≠ 0): their unnamed `$DATA` sizes and names
    fold into the base record.
- `AssembleTree(records) → FsNode` is a **pure function**: root = FRN 5,
  link children by parent index; skip system metafiles (records 0–15
  except root, `$`-prefixed root entries); orphans (missing parent) are
  dropped; cycle-safe.
- Progress: records parsed / total, then a `Done` report on completion.
  No incremental streaming — the tree appears when assembly finishes
  (seconds at MFT speed).

### Testing

- Record parser: synthetic hand-built FILE record byte fixtures (resident
  and non-resident `$DATA`, fixup application, DOS-name skipping).
- `AssembleTree`: pure-function tests (nesting, orphans, metafile
  skipping, extension-record size folding).
- Declutter: layout tests for the 14-dir cap, aggregate contents/size, and
  existing invariants.
- End-to-end: elevated `C:\` MFT scan compared against the walk for
  plausibility (file count same order, total size within a few %), plus
  timing.

## Out of scope

Named alternate data streams, hard-link deduplication, non-NTFS fast
paths (ReFS), MFT streaming into the live world.
