# CleverGirl v2: Declutter + MFT Implementation Plan

> **Renamed 2026-07-21:** This project was originally **CleverGirl** and is now
> **Hold Onto Your Bytes (HOYB)**. Namespaces (`CleverGirl.Core` → `HOYB.Core`),
> project folders (`src/CleverGirl.App` → `src/HOYB.App`), the solution
> (`HOYB.sln`), the executable (`HOYB.exe`), and the GitHub repo
> (`HouseOfLogicGH/HOYB`) all use the new name. This historical document is
> otherwise unchanged.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Cap per-level folder platforms at 14 with an aggregate "+ N folders" platform, and add WizTree-style NTFS MFT scanning for elevated whole-drive scans.

**Architecture:** Layout capping lives in `CleverGirl.Core/Layout.cs` (aggregate = synthetic FsNode + flagged LayoutNode). MFT reading splits into pure parsing (`MftParser`), pure tree assembly (`MftTreeBuilder`) — both unit-tested — and raw-volume I/O (`MftScanner`); `Scanner.Start` dispatches and falls back to the walk into the same root node.

**Tech Stack:** Existing .NET 8 solution; new P/Invoke: `CreateFileW`, `DeviceIoControl` (`FSCTL_GET_NTFS_VOLUME_DATA` = 0x00090064), `SetFilePointerEx`, `ReadFile`.

## Global Constraints

- `MaxDirsPerLevel` default **14**; `MaxDepth` default **2** (spec §A).
- Aggregate platform: dimmed slate, label `+ N folders`, size ~3.5×3, last in the children row (spec §A).
- MFT path requires Windows + volume root + NTFS + elevated; ANY runtime failure falls back to the walk into the same session root (spec §B).
- Named ADS, hard-link dedup, ReFS, MFT streaming: out of scope.

---

### Task 1: Core — layout declutter

**Files:**
- Modify: `src/CleverGirl.Core/Layout.cs`
- Test: `tests/CleverGirl.Tests/LayoutTests.cs`

**Interfaces (Produces):**

```csharp
public sealed record LayoutOptions(int MaxDepth = 2, int MaxTowersPerPlatform = 64,
    int MaxDirsPerLevel = 14, /* rest unchanged */);
public sealed class LayoutNode {
    // existing members unchanged, plus:
    public bool IsAggregateDirs;               // this platform stands in for CollapsedDirs
    public List<FsNode> CollapsedDirs = new(); // size-desc, only set when IsAggregateDirs
}
```

- [ ] **Step 1: Failing tests** — with 20 subdirectories of distinct sizes: exactly 14 real child platforms + 1 aggregate platform; aggregate's `CollapsedDirs` has the 6 smallest, sorted desc; aggregate's synthetic `Node.TotalSize` equals their sum; aggregate label node name is `+ 6 folders`; existing no-overlap invariant still passes including the aggregate platform; `MaxDepth=2` default cuts at depth 2.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3: Implement** — in `BuildSkeleton`: order dirs by `TotalSize` desc, recurse into the first `MaxDirsPerLevel`; when a remainder exists build a synthetic `FsNode { Name = $"+ {n} folders", FullPath = node.FullPath + "::collapsed", Kind = Directory, TotalSize = sum, FileCount = sum }` and a `Pending`/`LayoutNode` child with `IsAggregateDirs = true`, `CollapsedDirs = remainder`, `PlatformSize = (3.5f, 3f)`, no towers, no children — appended last so the width/position math handles it like any child.
- [ ] **Step 4:** Run → PASS (all 21+ tests).
- [ ] **Step 5:** Commit `feat(core): cap folder platforms per level with aggregate`.

### Task 2: App — aggregate platform UI

**Files:**
- Modify: `src/CleverGirl.App/SceneBuilder.cs`, `src/CleverGirl.App/Ui/Hud.cs`, `src/CleverGirl.App/App.cs`

**Interfaces:** Consumes `LayoutNode.IsAggregateDirs` / `CollapsedDirs` from Task 1; `App.RequestReRoot(FsNode)` already exists.

- [ ] **Step 1:** `SceneBuilder`: aggregate platforms use color `(0.16f, 0.18f, 0.22f, 1f)`, emissive 0.15; label = node name; no wires change (parent wire still drawn).
- [ ] **Step 2:** `Hud.DrawSelectedPanel`: when `sel.File is null && sel.Dir.IsAggregateDirs` → header `N hidden folders — <size>`, then `ImGui.BeginChild` (height 260) listing `CollapsedDirs` as `Selectable($"{name} — {size}")`; click → `app.RequestReRoot(dir)`. Hide Open/Reveal/Delete for this selection.
- [ ] **Step 3:** `App.OnLeftClick`: double-click on an aggregate platform does NOT re-root (synthetic node); single click selects only (no travel? travel is fine — keep FlyToPlatform). Guard `ReRoot` against synthetic nodes (`FullPath.EndsWith("::collapsed")` never re-rooted; belt-and-braces).
- [ ] **Step 4:** Manual verify via `--smoke-test` fb dump scanning `D:\repo\GitHub`: back rows show `+ N folders` platforms instead of endless fans. Commit `feat(app): aggregate folder platform with drill-in list`.

### Task 3: Core — MFT record parsing (pure)

**Files:**
- Create: `src/CleverGirl.Core/Mft/MftParser.cs`
- Test: `tests/CleverGirl.Tests/MftParserTests.cs`

**Interfaces (Produces):**

```csharp
public readonly record struct MftEntry(long Index, bool InUse, bool IsDirectory,
    long ParentIndex, string? Name, long AllocatedSize, long BaseIndex); // BaseIndex 0 = base record
public static class MftParser {
    public static bool ApplyFixups(Span<byte> record, int bytesPerSector);        // false = torn/invalid
    public static bool TryParseRecord(ReadOnlySpan<byte> record, long index, out MftEntry entry);
    public static List<(long Lcn, long Clusters)> ParseRunList(ReadOnlySpan<byte> run); // absolute LCNs
}
```

Record layout: magic `FILE` @0; USA offset u16 @4, USA count u16 @6; flags u16 @0x16 (1 = in use, 2 = directory); attrs offset u16 @0x14; base record u64 @0x20 (low 48 bits = index). Attribute header: type u32 @0 (0xFFFFFFFF ends), length u32 @4, nonResident u8 @8, nameLen u8 @9. Resident: contentLen u32 @0x10, contentOffset u16 @0x14. Non-resident: lowestVcn u64 @0x10, runListOffset u16 @0x20, allocatedSize u64 @0x28. `$FILE_NAME` (0x30) content: parentRef u64 @0 (low 48 bits), nameLen(chars) u8 @0x40, namespace u8 @0x41 (2 = DOS-only → skip), UTF-16LE name @0x42. `$DATA` (0x80): only unnamed (attr nameLen == 0); resident → contentLen; non-resident with lowestVcn == 0 → allocatedSize. Fixups: u16 USA[0] = check value; for each 512-byte sector, verify last u16 == check, replace with USA[1 + i].

- [ ] **Step 1: Failing tests** with a byte-fixture builder (test-local helper writing the offsets above into a 1024-byte array): fixup application restores sector tails and rejects mismatched check values; a record with resident `$FILE_NAME` (parent 5, name `test.txt`, ns 1) + resident `$DATA` (contentLen 500) parses to `MftEntry(Index, InUse: true, IsDirectory: false, ParentIndex: 5, "test.txt", 500, 0)`; non-resident `$DATA` (allocatedSize 8192, lowestVcn 0) yields 8192; DOS-only name (ns 2) yields Name null; directory flag sets IsDirectory; base-record ref ≠ 0 surfaces in BaseIndex. Runlist `21 04 00 10` style cases: `[0x21, 0x04, 0x00, 0x10, 0x21, 0x02, 0x10, 0xE0, 0x00]` → [(0x1000, 4), (0x1000-0x2000+0x1000... compute exact: second delta 0xE010 sign-extended = -8176 → (0x1000 - 8176 + ... )] — use two simple positive runs: `[0x21, 0x04, 0x34, 0x12, 0x11, 0x02, 0x10, 0x00]` → [(0x1234, 4), (0x1244, 2)].
- [ ] **Step 2:** FAIL → **Step 3:** implement → **Step 4:** PASS.
- [ ] **Step 5:** Commit `feat(core): NTFS FILE record and runlist parser`.

### Task 4: Core — tree assembly (pure)

**Files:**
- Create: `src/CleverGirl.Core/Mft/MftTreeBuilder.cs`
- Test: `tests/CleverGirl.Tests/MftTreeBuilderTests.cs`

**Interfaces (Produces):**

```csharp
public static class MftTreeBuilder {
    public const long RootIndex = 5;
    // entries keyed by Index; extension records must already be folded in
    public static FsNode AssembleTree(string volumeRoot, IReadOnlyDictionary<long, MftEntry> entries);
}
```

Rules: root = entry 5 → `FsNode { Name = volumeRoot, FullPath = volumeRoot, Kind = Directory }`. DFS from root over a parent→children index; skip entries with Index < 16 (except 5), `Name == null`, `!InUse`, or root-level names starting `'$'`. FullPath = `Path.Combine(parent, name)`. Orphans (parent not in dict / unreachable) drop out naturally via DFS. Files get `SizeOnDisk = AllocatedSize`.

- [ ] **Step 1: Failing tests**: 3-level nesting assembles with correct paths/sizes; orphan dropped; `$RECYCLE.BIN` at root KEPT (dir, doesn't start with `$`... it does — exception: keep `$RECYCLE.BIN` explicitly, easter egg needs it) — assert `$MFT`-style metafiles dropped but `$RECYCLE.BIN` kept; entry with parent = itself doesn't loop.
- [ ] **Step 2:** FAIL → **Step 3:** implement → **Step 4:** PASS → **Step 5:** Commit `feat(core): MFT tree assembly`.

### Task 5: Core — MftScanner (raw volume I/O) + dispatcher

**Files:**
- Create: `src/CleverGirl.Core/Mft/MftScanner.cs`
- Modify: `src/CleverGirl.Core/Scanner.cs`
- Test: existing suite must stay green (scanner walk unchanged; dispatch guarded off on test paths)

**Interfaces (Produces):**

```csharp
public static class MftScanner {
    public static bool IsElevated { get; }                    // WindowsPrincipal check, false off-Windows
    public static bool ShouldUse(string rootPath);            // Windows && volume root && NTFS && IsElevated
    public static void ScanInto(FsNode root, string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct);
}
// Scanner.ScanProgress gains: string? Note = null (optional, non-breaking)
```

`ScanInto`: `CreateFileW("\\.\C:", GENERIC_READ, share RW)` → `DeviceIoControl(FSCTL_GET_NTFS_VOLUME_DATA)` → `NTFS_VOLUME_DATA_BUFFER` (BytesPerCluster @32, BytesPerFileRecordSegment @36, MftValidDataLength @44, MftStartLcn @52 — see struct in code). Read record 0 at `MftStartLcn * BytesPerCluster`, fixup, walk attrs for non-resident `$DATA` runlist → MFT extents. Stream extents in 1 MiB aligned reads; for each `BytesPerFileRecordSegment` slice: fixup → `TryParseRecord` → fold into `Dictionary<long, MftEntry>` (extensions: add AllocatedSize into base, fill Name/parent if base lacks one). Progress every 100k records (`Directories`/`Files` counts, `Note: "MFT"`). Then `AssembleTree`, then under `Scanner.TreeLock` attach the assembled root's children into the session `root` (reparent + fix `Parent`), final `Done` report.

`Scanner.Start` body becomes:

```csharp
var completion = Task.Run(() =>
{
    if (MftScanner.ShouldUse(rootPath))
    {
        try { MftScanner.ScanInto(root, rootPath, progress, ct); return; }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            progress?.Report(new ScanProgress(0, 0, 0, rootPath, Done: false,
                Note: $"MFT scan failed ({e.Message}) — falling back to directory walk"));
            lock (TreeLock) root.Children.Clear();
        }
    }
    Scan(root, progress, ct);
}, ct);
```

- [ ] **Step 1:** Implement; `dotnet test` all green (walk paths untouched; `ShouldUse` false for temp dirs).
- [ ] **Step 2:** Elevated integration check (PowerShell `Start-Process -Verb RunAs` console run of a `--mft-test C:\` CLI flag added to Program.cs that prints file/dir counts, total size, elapsed) vs. walk numbers: same order of magnitude, MFT wall-time under ~15 s.
- [ ] **Step 3:** Commit `feat(core): NTFS MFT fast scan with walk fallback`.

### Task 6: App — elevation prompt + relaunch

**Files:**
- Modify: `src/CleverGirl.App/App.cs`, `src/CleverGirl.App/Ui/Splash.cs` (no change if prompt lives in App), `src/CleverGirl.App/Ui/Hud.cs` (Note toast)

- [ ] **Step 1:** In `App.StartScan`: if Windows && !`MftScanner.IsElevated` && path is NTFS volume root → stash `_elevationChoice = path` and open modal instead of scanning: text "Scan <X:\> at raptor speed? The MFT fast scan needs Administrator." Buttons: **Relaunch as Administrator** → `Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { Arguments = $"\"{path}\"", UseShellExecute = true, Verb = "runas" })` in try/catch (`Win32Exception` 1223 = UAC declined → toast "Staying un-elevated", fall through to walk) then `_window.Close()`; **Continue without** → normal `StartScan` path; escape/close → back to splash.
- [ ] **Step 2:** Surface `ScanProgress.Note` once as a toast (track last note seen).
- [ ] **Step 3:** Verify: non-elevated run, pick C:\ → prompt appears (fb dump); "Continue without" walks. Elevated `--mft-test` already proven in Task 5. Commit `feat(app): elevation prompt for MFT scan`.

### Task 7: Docs + finish

**Files:**
- Modify: `README.md`

- [ ] **Step 1:** README: MFT section (when it kicks in, elevation prompt, fallback), declutter note (`+ N folders` platforms, top-14), update controls table if needed.
- [ ] **Step 2:** Full `dotnet test`; publish win-x64; elevated end-to-end `C:\` scan in the real UI (manual or `--smoke-test` under elevation); commit `docs: v2 README`.
