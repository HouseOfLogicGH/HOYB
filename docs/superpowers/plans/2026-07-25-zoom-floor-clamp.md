# Zoom Floor Clamp Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Stop mouse-wheel zoom from driving the camera below the
platform surface and through tower geometry, without affecting WASD
flight or scripted camera animations.

**Architecture:** One-constant, one-line change in
`src/HOYB.App/Camera.cs`. No new types, no changes to `App.cs` (the
zoom input itself is unchanged — only how `Camera.Update` applies it).

**Tech Stack:** .NET 8, `System.Numerics` (already in use in this file).

## Global Constraints

- Only the mouse-wheel zoom path (`Camera.Update`'s `if (zoom != 0)`
  block) is clamped. WASD flight (the `if (move != Vector3.Zero)` block)
  and the scripted `FlyTo`/flight-interpolation code are unchanged.
- This is a flat world-space height floor (`Position.Y`), not per-object
  collision — deliberately, per the approved spec.
- No automated test is added — `HOYB.Tests` only covers `HOYB.Core`;
  `Camera.cs` lives in `HOYB.App`, which has no test project referencing
  it. Verification is manual (see Task 1, final step).

---

### Task 1: Clamp `Position.Y` during zoom

**Files:**
- Modify: `src/HOYB.App/Camera.cs:10` (new constant next to `MoveSpeed`)
- Modify: `src/HOYB.App/Camera.cs:56-62` (the zoom block in `Update`)

**Interfaces:**
- No new public interfaces — `MinCameraHeight` is a private implementation
  detail of `Camera`, not exposed.

- [ ] **Step 1: Add the floor constant**

In `src/HOYB.App/Camera.cs`, add a constant next to the existing public
fields (around line 10):

```csharp
    public Vector3 Position = new(0, 14, -26);
    public float Yaw;            // radians; 0 looks toward +Z
    public float Pitch = -0.35f;
    public float MoveSpeed = 18f;

    private const float MinCameraHeight = 1.0f; // stays above the platform surface (Y=0) when zooming in
```

- [ ] **Step 2: Clamp inside the zoom block**

In `Camera.Update` (currently lines 56-62), change:

```csharp
        if (zoom != 0)
        {
            // step grows with altitude so zooming feels the same up close and far out
            float step = MathF.Max(2.5f, MathF.Abs(Position.Y) * 0.22f);
            Position += Forward * zoom * step;
            _flying = false;
        }
```

to:

```csharp
        if (zoom != 0)
        {
            // step grows with altitude so zooming feels the same up close and far out
            float step = MathF.Max(2.5f, MathF.Abs(Position.Y) * 0.22f);
            Position += Forward * zoom * step;
            Position.Y = MathF.Max(Position.Y, MinCameraHeight);
            _flying = false;
        }
```

- [ ] **Step 3: Build to confirm it compiles**

Run: `dotnet build src/HOYB.App/HOYB.App.csproj`
Expected: `Build succeeded.`

- [ ] **Step 4: Commit**

```bash
git add src/HOYB.App/Camera.cs
git commit -m "fix: clamp camera height so zoom can't pass through the floor"
```

- [ ] **Step 5: Manual verification (perform yourself — not automatable without driving mouse/keyboard input)**

1. Run `dotnet run --project src/HOYB.App -- <a folder with several files/subfolders>`.
2. Pitch the camera steeply downward (mouse-look) so it's looking mostly
   at the ground/a platform, then scroll to zoom in repeatedly. Confirm
   the camera stops descending at a fixed height above the platform
   instead of passing through it or through nearby towers.
3. Level the camera out (pitch near 0 or looking upward) and zoom in.
   Confirm this feels unchanged from before — the floor should rarely or
   never be reached in this case, since `Forward.Y` is near zero.
4. Fly down manually with `Q` (or `Ctrl`) below the new floor height,
   then zoom in with the mouse wheel. Confirm zoom still works (it can
   move the camera further, including staying below the floor if you're
   zooming while pitched such that the zoom step's Y-delta is small, or
   rising back above the floor if it isn't) — the floor is a *lower
   bound applied after each zoom step*, not a hard wall that blocks WASD
   from going below it.
