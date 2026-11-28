# 00 - Baseline and inventory

[Roadmap](README.md) | [Workspace design](workspace-design.md) | [Next: docking spike](01-docking-spike.md)

**Prerequisites:** None. This milestone and the docking spike can run independently.

**Scope:** Establish what v2 needs to preserve and how to verify it. Do not change production behavior.

## Implementation checklist

- [x] **V2-00A - Inventory the current workspace.** See the [feature inventory](feature-inventory.md) for entry points, enablement, tool-state side effects, and proposed v2 destinations or retirements. It covers the four sidebar tabs, canvas toolbar/context menu, welcome screen, dialogs, and keyboard ownership. The source trace includes tab-dependent tool deactivation and input, Construction across Measure and Transform, and separate V2-04B release decisions for Camera and Overlay Mode.
- [ ] **V2-00B - Establish document and file fixtures.** Use redistributable or synthetic images and `.mcm` files, including a v1 package with a non-uniformly resized image and calibrated measurements. Record its bitmap and saved grid dimensions, stretch mode, overlay positions, and measured values. Cover an older package with missing optional data, construction, markup text/shapes, and measurement and markup ink. Capture the expected archive members and image outputs. Keep fixture provenance and reproduction steps with the tests or evidence.
- [ ] **V2-00C - Record behavior and performance baselines.** Characterize zoom/pan/pinch, fit and actual size, pixel precision and arrow-key nudge, tool entry/exit, undo/redo, and save/export (including when a pending transform is applied). Capture reference exports with no overlays, with each annotation layer separately, and with both; record options and alignment. Cover open dialog, recents, paste, drop, sample image, Explorer `.mcm` activation, and packaged Share; capture Camera and Overlay Mode behavior for their release decisions. Record repeatable startup, large-image open/edit, and open/close resource measurements; define budgets against those observations before tuning.

### Evidence to capture

| Area | Representative checks |
|---|---|
| **Transform and navigation** | Manual and detected perspective corners, aspect ratio, crop/resize, rotate/flip, tri-fold, unwarp, edge/grid corrections, minimap, precision loupe, and behavior on zoom/resize |
| **Image** | Local and full-image adjustment, lens correction, point/region pickers, histogram, and behavior when a geometric adjustment would invalidate measurements |
| **Measure and Construction** | Distance, angle, rectangle, polygon, circle, horizontal/vertical guides, freehand length, calibration, construction points/lines/faces, selection/visibility, and project round-trip |
| **Markup** | Pen/highlighter, shapes, text editing, grouping/move/resize/delete, clipboard behavior, and undo/redo |
| **File and recovery** | Explicit `.mcm` save versus image export, recents and autosave recovery, share and destination-folder actions, and failed/canceled open or save |

Use the existing project and MSTest paths for the baseline, on Windows with the SDK from `global.json`:

```powershell
dotnet build .\MagickCrop\MagickCrop.csproj
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=x64
```

Check the current [PR CI workflow](../../.github/workflows/pr-ci.yml) if selectors or environments have changed. Record the commit, machine/architecture, fixture, and test procedure so later sessions can repeat comparable checks. Do not use manual observations as substitutes for automated tests where a stable model-level assertion is possible.

## Test to know

- [ ] **V2-00-T1 - Can we reproduce the baseline?** After V2-00C, run the build and tests above and distinguish existing failures from new regressions. Reopen the non-uniformly resized v1 fixture, check its calibration and overlay placement at two zoom levels, and reproduce the reference exports. Verify the inventory lists Camera and Overlay Mode and names where their release decision is recorded. Stop before milestone 02 until another session has enough evidence to repeat these comparisons.

## Exit gate

V2-00-T1 passes. Every current behavior has a proposed v2 destination, a recorded retirement decision, or a named milestone that owns the unresolved decision. There is a repeatable comparison for save/load, editing precision, and performance. Existing failures are identified before a behavior-preserving extraction begins.

**Handoff:** V2-00A completed by tracing the XAML, handlers, and command bindings at `355005634a5f78e263b0d59dc321b4f986d47d8c`. The [feature inventory](feature-inventory.md) separates shipped entry points, hidden or unbound paths, and proposed destinations. Next: **V2-00B**, create the reproducible `.mcm` and image fixtures. No fixture, runtime, performance, or build/test results have been captured; V2-00B, V2-00C and V2-00-T1 remain open. In V2-00C, check pending vs. applied transform export, Measure's cross-layer Clear all, and keyboard precedence against a running build. No sample-image entry was found, and Overlay Mode is wired but hidden; record those as availability limits rather than as exercised UI paths. Camera and Overlay Mode decisions stay with [V2-04B](04-workspace.md#implementation-checklist).
