# 04 - Deliver the v2 workspace

[Roadmap](README.md) | [Workspace design](workspace-design.md) | [Next: release](05-release.md)

**Prerequisites:** [01 - Docking spike](01-docking-spike.md) and [03 - Document lifetime](03-document-lifetime.md).

**Scope:** Build the new shell behind a preview switch. Port workflows in vertical slices, not by moving all XAML first and wiring up behavior later.

## Implementation checklist

- [ ] **V2-04A - Add the shell and docking bridge with a pilot workflow.** Host app-owned sessions and registered panes through AvalonDock. Add fixed ribbon, left tool rail, status bar, and welcome layout behind the preview switch; the legacy shell stays the default. Wire tab title/dirty state, activation, and close requests through the workspace. For the pilot, wire only photo and `.mcm` open, project save/reopen, the distance and calibration slice, undo/redo, and one floating Tool Options pane with layout save/restore. A floating inspector keeps the current document context and never causes an implicit document close.
- [ ] **V2-04B - Port File and View/navigation.** Use shared commands for open/import, recents, save, export, share, destination folder, undo/redo, fit/actual size, and pane visibility. Restore per-document zoom/pan without resetting on pane resizing. Reuse the minimap for Navigator. Before porting the remaining welcome/import paths, record a keep, change, or retire decision for Camera and Overlay Mode. If retained, route Camera through the shared import pipeline and give Overlay Mode an explicit host and lifetime; it cannot assume an image or `.mcm` tab. Verify startup/empty state, document reordering, drag/drop, clipboard, and text-entry shortcut priority.
- [ ] **V2-04C - Port Measure and Construction.** Put interactive modes in the rail, calibration and selected-object details in Measurements, and document actions in the ribbon. Cover every existing measurement type, guides, stroke lengths, construction selection/geometry, visibility, and units. Construction must still work when used by a transform; do not couple that ability to a ribbon tab.
- [ ] **V2-04D - Port Transform.** Map crop, resize, rotate/flip, perspective detection and correction, tri-fold, unwarp, edge/grid correction, aspect ratio, and related options. Verify preview/apply/cancel, keyboard nudge, handle precision, effects on overlays, and the established export behavior. Keep ribbon changes and pane movement independent of the active transform gesture.
- [ ] **V2-04E - Port Image adjustments.** Move adjustments, effects, local region/picker workflows, lens correction, and applicable document info/histogram into the new locations. Check that enabled state and progress follow the intended document and that large or slow edits cannot corrupt another tab.
- [ ] **V2-04F - Port Markup.** Move pen/highlighter, text, shapes, selections, and style settings to shared tool and command state. Verify markup group operations, `Escape`, delete, text editing/undo, color/size controls, and saved markup and ink after tab switches.
- [ ] **V2-04G - Complete user layout persistence and recovery.** Extend the pilot layout using versioned, per-user storage and stable pane IDs (`tool-options`, `measurements`, `navigator`, and IDs for optional panes). Restore pane topology against live registrations without using stale entries to reopen files. Skip unknown panes, introduce new defaults predictably, constrain invalid floating bounds, and fall back to the built-in layout on failure. Reset Workspace must preserve sessions, selection, and in-progress operations.

After **V2-04-T1** passes, the remaining feature slices and layout work can be ordered by readiness if they don't conflict in shared shell files. Verify layout against all release panes. For each slice, deliver commands, options, canvas behavior, persistence, shortcuts, and accessibility together. Do not fork the editor logic between the preview and the legacy shell.

## Test to know

- [ ] **V2-04-T1 - Does the first real workflow work across two tabs?** After V2-04A, pause and run the [first end-to-end demo](README.md#first-end-to-end-demo) on Windows. The distance, calibration, undo/redo, and save must target only the intended tab, including with Tool Options floating. After restart the pane layout must return without recreating stale document tabs. Stop here until the demo passes; do not start V2-04B through V2-04G to work around pilot failures.
- [ ] **V2-04-T2 - Does the preview preserve the baseline workflows?** After the remaining slices, compare against the feature inventory and repeat the demo with all release panes registered. Also switch tabs during a pending transform or slow adjustment, check annotated export alignment with a floating pane, and reset the layout with work pending. Record any intentional differences, including the Camera and Overlay Mode decisions. Stop before milestone 05.

## Exit gate

V2-04-T1 and V2-04-T2 pass. The preview supports the [baseline feature inventory](00-baseline.md) or has an explicit, agreed disposition for each difference. Dock/floating interactions, tool activation, narrow widths, focus, and layout recovery behave as specified.

**Handoff:** Not started. Record how to enable and disable the preview, feature parity evidence, any decided omissions, and remaining release risks here.
