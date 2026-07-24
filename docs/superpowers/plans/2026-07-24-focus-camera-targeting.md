# Focus Camera Targeting Fix Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make `App.FlyOverview()` aim the camera at the focused folder's
own platform (always at the scene origin) instead of the bounding-box
center of its children, so scroll-wheel zoom after focusing a folder
walks the camera toward the folder, not into the middle of its children.

**Architecture:** One-function change in `src/HOYB.App/App.cs`. No new
types, no changes to `Camera.cs` or `FlyToPlatform`.

**Tech Stack:** .NET 8, `System.Numerics.Vector3` (already in use in this
file).

## Global Constraints

- `FlyToPlatform` (`App.cs:513-518`) is unchanged — it already targets
  `ln.PlatformCenter` correctly.
- `Camera.cs` is unchanged — this is purely about which point is passed
  into the existing `Camera.FlyTo(eye, lookTarget, seconds)`.
- The bounding-box computation (`min`/`max` over `s.PickTargets`) stays —
  it's still needed to size the pull-back distance (`span`) so the whole
  subtree fits in view. Only the eye's X coordinate and the look target
  change.
- No automated test is added — `HOYB.Tests` only covers `HOYB.Core`; this
  change lives entirely in `HOYB.App`, which has no test project
  referencing it. Verification is manual (see Task 1, final step).

---

### Task 1: Anchor `FlyOverview()`'s eye and look target on the focus root

**Files:**
- Modify: `src/HOYB.App/App.cs:520-534`

**Interfaces:**
- Consumes (unchanged, from existing code): `App._scene` (`Scene?`),
  `Scene.PickTargets` (`List<PickTarget>`, each with `Vector3 Min` /
  `Vector3 Max`), `App._camera.FlyTo(Vector3 eye, Vector3 lookTarget,
  float seconds)`.
- No new interfaces produced — `FlyOverview()` remains a private
  parameterless method called from `App.cs:429` (after a re-root scene
  swap) and `App.cs:477` (the `F` key).

- [ ] **Step 1: Change the eye and look-target calculation**

In `src/HOYB.App/App.cs`, change `FlyOverview()` (currently lines
520-534) from:

```csharp
    private void FlyOverview()
    {
        if (_scene is not { } s || s.PickTargets.Count == 0) return;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var t in s.PickTargets)
        {
            min = Vector3.Min(min, t.Min);
            max = Vector3.Max(max, t.Max);
        }
        var center = (min + max) / 2;
        float span = MathF.Max(max.X - min.X, max.Z - min.Z);
        var eye = new Vector3(center.X, MathF.Max(14f, span * 0.30f), min.Z - MathF.Max(16f, span * 0.28f));
        _camera.FlyTo(eye, center with { Y = 0 }, 1.4f);
    }
```

to:

```csharp
    private void FlyOverview()
    {
        if (_scene is not { } s || s.PickTargets.Count == 0) return;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var t in s.PickTargets)
        {
            min = Vector3.Min(min, t.Min);
            max = Vector3.Max(max, t.Max);
        }
        float span = MathF.Max(max.X - min.X, max.Z - min.Z);
        // The focused folder's own platform is always at the scene origin
        // (Layout.cs: "children fan out toward +Z from the focus root,
        // which is centered at the origin") — aim here, not at the
        // bounding-box center of the children, so zooming in afterward
        // approaches the folder itself.
        var eye = new Vector3(0, MathF.Max(14f, span * 0.30f), min.Z - MathF.Max(16f, span * 0.28f));
        _camera.FlyTo(eye, Vector3.Zero, 1.4f);
    }
```

(`center` is no longer used anywhere in this method and is removed.)

- [ ] **Step 2: Build to confirm it compiles**

Run: `dotnet build src/HOYB.App/HOYB.App.csproj`
Expected: `Build succeeded.`

- [ ] **Step 3: Commit**

```bash
git add src/HOYB.App/App.cs
git commit -m "fix: aim focus-overview camera at the focused folder, not its children's centroid"
```

- [ ] **Step 4: Manual verification (perform yourself — not automatable without driving mouse/keyboard input)**

1. Run `dotnet run --project src/HOYB.App -- <some drive or folder with several subfolders>`.
2. Double-click a folder platform with multiple children to re-root into
   it. Confirm the overview shot lands with the folder's own platform
   roughly centered/near in the view (not off to one side).
3. Scroll the mouse wheel forward (zoom in) repeatedly. Confirm the
   camera approaches the folder's own platform and towers, rather than
   flying past it into the middle of a child folder's platform.
4. Fly to an arbitrary position/angle (WASD + mouse-look), then press
   `F`. Confirm the camera reframes with the currently-focused folder
   centered the same way, and that zooming in afterward again approaches
   the folder.
