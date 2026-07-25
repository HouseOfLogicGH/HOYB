# Zoom Floor Clamp — Design

**Date:** 2026-07-25
**Status:** Approved

## Problem

`Camera.Update`'s mouse-wheel zoom (`Position += Forward * zoom * step`,
`Camera.cs`) has no lower bound. Since `Forward.Y` is nonzero whenever the
camera is pitched up or down, scrolling in while looking downward can
drive `Position.Y` below the platform surface (platforms occupy
`Y ∈ [-PlatformThickness/2, 0]`, per `Layout.cs`'s `PlatformThickness =
0.3f`) and through tower geometry (towers rise from `Y = 0` up to
`MaxHeight = 14f`). There's no collision system in the app today, so
nothing stops this.

## Design

- Add a constant to `Camera.cs`: `MinCameraHeight = 1.0f` — comfortably
  above the platform's top surface (`Y = 0`) without being restrictive
  when looking closely at short towers.
- In `Camera.Update`, inside the existing `if (zoom != 0)` block, after
  `Position += Forward * zoom * step;`, add:
  `Position.Y = MathF.Max(Position.Y, MinCameraHeight);`

### Scope

This clamps only the mouse-wheel zoom path, per the specific request.
Explicitly out of scope:

- WASD flight (including `Q`/`E` up/down) — unclamped, unchanged.
- `Camera.FlyTo` scripted animations (selection, re-root, frame-everything)
  — unchanged; these already target positions well above ground by
  construction and aren't part of the reported problem.
- Any real collision detection against tower/platform bounding boxes —
  this is a flat world-space height floor, not per-object collision. A
  camera at a shallow pitch, far from any object, still can't go below
  `Y = 1.0`, even where no geometry is actually present at that point in
  space. This tradeoff was chosen explicitly over per-object collision,
  which would be a substantially larger feature.

## Testing

Manual only, consistent with the rest of `HOYB.App` (no automated test
project covers it): zoom in while pitched steeply downward, near a tower
or platform, and confirm the camera stops at `Y = 1.0` instead of passing
through the geometry. Confirm zooming while pitched upward or level is
unaffected (never reaches the floor, so no behavior change). Confirm
WASD `Q` (down) still allows going below `Y = 1.0` if the user explicitly
flies there — this floor is zoom-only, not a general height limit.
