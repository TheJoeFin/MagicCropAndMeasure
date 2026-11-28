# 02 - Extract the single-document editor

[Roadmap](README.md) | [Workspace design](workspace-design.md) | [Next: document lifetime](03-document-lifetime.md)

**Prerequisite:** [00 - Baseline and inventory](00-baseline.md). The docking spike need not be complete.

**Scope:** Extract behind the existing shell, with one active editor and the same user-visible behavior. Do not add AvalonDock, change the save format, or redesign tools in this milestone.

## Implementation checklist

- [x] **V2-02A - Define editor ownership.** Inventory the `MainWindow` partials, `IMainWindowView`, and WPF controls that find `Application.Current.MainWindow`. Replace global lookups with explicit owning-editor callbacks/events in small groups. Separate dialog-owner lookup from editor identity. Characterize the affected copy/remove actions and event lifetime before moving callers.
- [x] **V2-02B - Host the viewport in an `EditorSurface`.** Move the visual stack and input wiring coherently: image, overlay order, ink and masks, adorners, selection/handles, viewport transforms, and pinch/mouse routing. Keep a narrow compatibility adapter for legacy window commands. Preserve named-element bindings where they are still needed, and pair event registration and unregistration so repeated load/unload is safe.
- [x] **V2-02C - Give tools an explicit lifecycle.** Define activate, deactivate, input, commit, and cancel behavior. Move overlay hit-testing, gizmo state, and exclusivity out of `ToolsTabControl_SelectionChanged` and toggle enumeration. Retain the old shell's tab-triggered behavior via an adapter for now. Verify shared Construction behavior on Measure and Transform, pixel precision, capture release, text focus, `Escape`, and nudge.
- [x] **V2-02D - Pilot a feature slice.** Extract distance measurement and calibration as one usable feature with explicit options, gestures, selection/visibility, value/unit updates, and persistence mapping. Reuse the existing control and geometry/formatting helpers. Document the boundary so later feature migrations can follow it without forcing unrelated tools into the same inheritance hierarchy.

Treat each extraction as a behavior-preserving operation. When moving a C# symbol, account for source-generated commands, all partial declarations, named XAML bindings, and serialization names. A saved project can temporarily use the old control-derived snapshot path; do not make that path the dependency of the new surface or keep it once headless document persistence is available.

## Test to know

- [ ] **V2-02-T1 - Is the extracted viewport equivalent?** After V2-02B, open the v1 calibration fixture in the legacy shell and exercise fit, zoom, pan, pinch, and precision against the baseline. Unload and reload the editor surface in the host or a harness; one input should still produce one response and the overlays should stay aligned. Stop before moving tool lifecycle logic in V2-02C.
- [ ] **V2-02-T2 - Does the first tool work through its editor owner?** After V2-02D, place and edit a calibrated distance, cancel an unfinished gesture with `Escape`, and verify Construction hit-testing on both Measure and Transform. Save and reopen the fixture and compare units, values, and positions. Verify the pilot does not need a global window lookup and list remaining view-backed state. Stop before milestone 03.

## Exit gate

V2-02-T1 and V2-02-T2 pass. The current UI still supports the baseline workflows, including existing keyboard actions and tool exclusivity. The pilot demonstrates that an editor can use its own context instead of the application window.

**Handoff:** The legacy `MainWindow` hosts the same `EditorSurface` used by the preview. `IMainWindowView` supplies the view model's editor context; overlay dialogs inherit a presenter from their host, and recent/open callbacks identify the owning editor explicitly. `EditorSurface.Tools` owns active measurement and Construction modes and overlay editability; the legacy sidebar still adapts tab changes. `EditorSurface.Distance` owns draft, commit, and cancellation and reuses the existing distance control and DTO. Calibration and the other gesture implementations still run in the shared surface.

The ARM64 Release build and all 41 tests passed at this checkpoint, including dialog-host isolation. Later workspace tests cover the distance save/reopen, basis stability, and Construction activation while Resize remains pending. The legacy-window viewport, pinch, precision, and interactive placement comparisons in V2-02-T1/T2 remain unrun; the user elected to continue the implementation without the desktop gates.
