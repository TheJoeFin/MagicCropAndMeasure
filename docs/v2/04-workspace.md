# 04 - Deliver the v2 workspace

[Roadmap](README.md) | [Workspace design](workspace-design.md) | [Next: release](05-release.md)

**Prerequisites:** [01 - Docking spike](01-docking-spike.md) and [03 - Document lifetime](03-document-lifetime.md).

**Scope:** Build the new shell behind a preview switch. Port workflows in vertical slices, not by moving all XAML first and wiring up behavior later.

## Implementation checklist

- [x] **V2-04A - Add the shell and docking bridge with a pilot workflow.** Host app-owned sessions and registered panes through AvalonDock. Add fixed ribbon, left tool rail, status bar, and welcome layout behind the preview switch for the pilot. Wire tab title/dirty state, activation, and close requests through the workspace. For the pilot, wire only photo and `.mcm` open, project save/reopen, the distance and calibration slice, undo/redo, and one floating Tool Options pane with layout save/restore. A floating inspector keeps the current document context and never causes an implicit document close.
- [x] **V2-04B - Port File and View/navigation.** Use shared commands for open/import, recents, save, export, share, destination folder, undo/redo, fit/actual size, and pane visibility. Restore per-document zoom/pan without resetting on pane resizing. Reuse the minimap for Navigator. Before porting the remaining welcome/import paths, record a keep, change, or retire decision for Camera and Overlay Mode. If retained, route Camera through the shared import pipeline and give Overlay Mode an explicit host and lifetime; it cannot assume an image or `.mcm` tab. Verify startup/empty state, document reordering, drag/drop, clipboard, and text-entry shortcut priority.
- [x] **V2-04C - Port Measure and Construction.** Put interactive modes in the rail, calibration and selected-object details in Measurements, and document actions in the ribbon. Cover every existing measurement type, guides, stroke lengths, construction selection/geometry, visibility, and units. Construction must still work when used by a transform; do not couple that ability to a ribbon tab.
- [x] **V2-04D - Port Transform.** Map crop, resize, rotate/flip, perspective detection and correction, tri-fold, unwarp, edge/grid correction, aspect ratio, and related options. Verify preview/apply/cancel, keyboard nudge, handle precision, effects on overlays, and the established export behavior. Keep ribbon changes and pane movement independent of the active transform gesture.
- [x] **V2-04E - Port Image adjustments.** Move adjustments, effects, local region/picker workflows, lens correction, and applicable document info/histogram into the new locations. Check that enabled state and progress follow the intended document and that large or slow edits cannot corrupt another tab.
- [x] **V2-04F - Port Markup.** Move pen/highlighter, text, shapes, selections, and style settings to shared tool and command state. Verify markup group operations, `Escape`, delete, text editing/undo, color/size controls, and saved markup and ink after tab switches.
- [x] **V2-04G - Complete user layout persistence and recovery.** Extend the pilot layout using versioned, per-user storage and stable pane IDs (`tool-options`, `measurements`, `navigator`, and IDs for optional panes). Restore pane topology against live registrations without using stale entries to reopen files. Skip unknown panes, introduce new defaults predictably, constrain invalid floating bounds, and fall back to the built-in layout on failure. Reset Workspace must preserve sessions, selection, and in-progress operations.

After **V2-04-T1** passes, the remaining feature slices and layout work can be ordered by readiness if they don't conflict in shared shell files. Verify layout against all release panes. For each slice, deliver commands, options, canvas behavior, persistence, shortcuts, and accessibility together. Do not fork the editor logic between the preview and the legacy shell.

## Test to know

- [ ] **V2-04-T1 - Does the first real workflow work across two tabs?** After V2-04A, pause and run the [first end-to-end demo](README.md#first-end-to-end-demo) on Windows. The distance, calibration, undo/redo, and save must target only the intended tab, including with Tool Options floating. After restart the pane layout must return without recreating stale document tabs. Stop here until the demo passes; do not start V2-04B through V2-04G to work around pilot failures.
- [ ] **V2-04-T2 - Does the preview preserve the baseline workflows?** After the remaining slices, compare against the feature inventory and repeat the demo with all release panes registered. Also switch tabs during a pending transform or slow adjustment, check annotated export alignment with a floating pane, and reset the layout with work pending. Record any intentional differences, including the Camera and Overlay Mode decisions. Stop before milestone 05.

## Exit gate

V2-04-T1 and V2-04-T2 pass. The preview supports the [baseline feature inventory](00-baseline.md) or has an explicit, agreed disposition for each difference. Dock/floating interactions, tool activation, narrow widths, focus, and layout recovery behave as specified.

## Handoff

The implementation through V2-04G is in the workspace. It was opt-in for the pilot and now opens by default at the user's request. The desktop gates were deferred, so V2-04-T1/T2 and the exit gate are still open.

Run the published preview from the repository root:

```powershell
& .\bld\WorkspacePreview\win-arm64-navigator-zoom\MagickCrop.exe
```

Use `--legacy-workspace` or set `MAGICKCROP_WORKSPACE_PREVIEW=0` to opt out. `--workspace-preview` still selects the new workspace explicitly, but `--legacy-workspace` wins if both flags are present. Workspace layout, recents, and recovery are stored under `%LOCALAPPDATA%\MagickCrop\Workspace`; the layout never reopens documents. Measurements, Navigator, and Histogram remain dockable. Tool options now sit below the command bar; saved layouts ignore the old Options pane. The preview does not support floating documents; split document groups are not a verified preview workflow.

Navigator contains the active tab's zoom slider, percentage, and minimap. Zoom reset, fit commands, Actual size, and Allow handles outside image are on the View menu instead of the floating Canvas bar. The legacy Canvas bar is unchanged.

| Workflow | Automated evidence |
|---|---|
| File, View, and Measure | Photo and v1 `.mcm` open together; duplicate-path open activates the existing tab; a failed open leaves the current tab active. Changing the editor's viewport size and zoom does not change the saved coordinate basis or revision. Distance history, calibration, and save/reopen stay in the intended tab. |
| Transform and Construction | Construction activation, tab changes, and layout reset preserve a pending Resize. Pan cancels it. Rotation and undoable Reset to Original change only the initiating document. |
| Image and Markup | A pending adjustment blocks conflicting work on its tab without disabling the other tab. Histogram wiring follows the edited raster. Text drafts stay out of snapshots until committed; mixed ink/shape/text selection, delete, undo, and save/reopen preserve the other layer. |
| Layout | The production bridge restores hidden, auto-hidden, and floating pane models, registers missing panes, skips unknown and duplicate IDs and stale documents, constrains invalid floating bounds, and falls back without rewriting malformed XML. The same open sessions, tab order, and selection survive reset. |

**Preview decisions:** Keep packaged Camera when a capture device is available; captured photos use the same import pipeline as pasted images. Leave the already-hidden Overlay Mode unexposed in the preview and unchanged in legacy. The preview's Clear Measurements and Clear Markup commands affect only their named layer. Reset to Original is undoable per tab. Preview-native recents are path entries without legacy thumbnail or removal UI; existing legacy recent entries can still be opened.

**Build evidence:** Windows 11 ARM64 (build 26300), .NET SDK 10.0.404, Release. All **62 tests** pass in the default-on build, including startup policy cases for ordinary launch, .mcm activation arguments, and legacy opt-out. Full-suite checkpoints for the workspace were 48 after the pilot/File and Measure wiring, 49 after Transform, 50 after Image, 51 after Markup, and 52 after layout recovery. The self-contained `win-arm64` publish contains the app, all four pinned AvalonDock assemblies, the AvalonDock license, and the bundled sample image. No app executable was launched.

The original preview's Arc template showed pane titles without their content. The fixed build has a WPF visual-tree regression test that renders all four docked panes, switches documents, and resets the layout in a hidden host. The test exercises Navigator zoom and the View sizing commands without altering the project revision. A separate test checks that Allow outside persists and follows the active tab. This does not sign off native floating-pane behavior.

```powershell
dotnet build .\MagickCrop\MagickCrop.csproj -c Release -p:Platform=ARM64
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=ARM64 --no-restore
dotnet publish .\MagickCrop\MagickCrop.csproj -c Release -p:Platform=ARM64 -r win-arm64 --self-contained -o .\bld\WorkspacePreview\win-arm64-navigator-zoom
```

**Desktop sign-off:** Use disposable copies of the v1 fixtures. Run the V2-04-T1 demo and the V2-04-T2 workflow comparison, especially floating-pane focus/calibration, text and transform shortcuts, pending versus applied exports, narrow-window and high-contrast behavior, mixed-DPI/monitor removal, and packaged Share and Camera. The model tests do not exercise native drag/float/focus or prove baseline export alignment.
