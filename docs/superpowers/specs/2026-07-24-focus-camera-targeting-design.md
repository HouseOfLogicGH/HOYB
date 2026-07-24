# Focus Camera Targeting Fix — Design

**Date:** 2026-07-24
**Status:** Approved

## Problem

When a folder is focused (re-rooted into via double-click, `Backspace`,
`Home`, or a breadcrumb click), the camera flies to an overview shot via
`App.FlyOverview()` (`App.cs:520-534`). That function aims the camera at
the bounding-box center of *everything currently visible* — the focused
folder's own platform plus every tower and child platform beneath it.

Per `Layout.cs:83`'s own doc comment, "children fan out toward +Z from
the focus root, which is centered at the origin" — the focused folder's
platform is always at `(0, 0, 0)` in the freshly-built scene. Because the
children extend away from it in +Z, the bounding-box center gets pulled
forward into the middle of the child layout. Since the camera's forward
direction (and therefore where scroll-wheel zoom carries you) stays
locked to whatever point `FlyTo` was last aimed at, zooming in after
focusing a folder walks the camera into the middle of the children
instead of toward the folder itself.

## Design

### `App.FlyOverview()` (`App.cs:520-534`)

Keep using the full scene's bounding box (`min`/`max` over
`s.PickTargets`) to size the pull-back distance and eye height — that
part already works correctly and keeps the whole subtree in view. Change
only what point the camera is anchored on and aimed at:

- **Eye X** is `0` (the root platform's X) instead of `center.X` (the
  bounding-box center's X). Eye Y and Z keep their existing formulas
  (`MathF.Max(14f, span * 0.30f)` and `min.Z - MathF.Max(16f, span *
  0.28f)`).
- **Look target** is `Vector3.Zero` (the root platform's position — Y is
  already 0 for every platform) instead of `center with { Y = 0 }`.

This gives a straight-on, symmetric view: the camera sits directly behind
and above the focused folder, pulled back far enough to see its children,
but pointed at the folder itself. Continuing to scroll-zoom afterward
walks the camera toward the folder, not into the child cluster.

`FlyOverview()` is shared by every focus path (`ReRoot` via double-click /
`Backspace` / `Home` / breadcrumb, and the `F` "frame everything" key), so
this fix applies uniformly to all of them with a single change.

### Out of scope

- `Camera.cs` — unchanged. This is purely about which point gets passed
  into the existing `FlyTo(eye, lookTarget, seconds)`.
- `App.FlyToPlatform()` (single-click select) — unchanged; it already
  targets `ln.PlatformCenter` correctly.
- Any change to zoom speed/step math in `Camera.Update`.

## Testing

Manual only, consistent with the rest of `HOYB.App` (no automated tests
exist at this layer): re-root into a folder with several children, scroll
to zoom in, and confirm the camera approaches the folder's own platform
rather than passing into a child tower. Press `F` from an arbitrary
vantage point inside a focused folder and confirm the same re-centering
occurs.
