# 03 - Establish document lifetime

[Roadmap](README.md) | [Workspace design](workspace-design.md) | [Next: workspace](04-workspace.md)

**Prerequisite:** [02 - Editor extraction](02-editor-extraction.md).

**Scope:** Prove that two real sessions coexist and can save, edit, and close correctly, independent of the UI that will later host them. Keep individual PRs focused on model/history, persistence, or entry-point changes.

## Implementation checklist

- [x] **V2-03A - Define `EditorDocumentSession` identity, state, and recovery ownership.** Separate session ID, persisted project ID, normalized source/explicit save path, recovery slot, and display name. Decide duplicate open, copied-project, Save As, and cached recovery behavior before building autosave. The current recovery store keys packages by project ID and rewrites the recents index wholesale; define who may update each recovery slot and the index. Decide whether Explorer and Share activations redirect to a running instance or support concurrent writers. Do not treat matching display names as identity. Define a revision for all committed `.mcm` state, including image, calibration, units, geometry, and annotations; distinguish it from the image revision and from viewport changes. Put active-document selection in the workspace and define how each session is disposed.
- [ ] **V2-03B - Establish the coordinate basis, then move committed edits out of controls.** Characterize the v1 grid dimensions and stretch mode used to interpret saved overlay coordinates. Define the mapping between that basis, image pixels, and the live viewport before migrating overlays. Migrate by feature family: measurements and guides, construction, then ink and markup. Keep the existing DTOs and coordinate semantics at the `.mcm` boundary. Project model state to controls, but do not derive saved geometry from the currently realized viewport. Test each family against the view-independent snapshot and v1 fixtures.
- [x] **V2-03C - Make history and image work session-owned.** Remove live `Image`/`Canvas` retention from document history as each edit family migrates. Preserve the existing temp-file image pipeline and observable undo/redo semantics. Capture document ID and the revision that work depends on, serialize incompatible operations, and document cancellation, stale completions, and close behavior. Keep temp images, history files, and snapshots alive until no operation can use them; never delete the original.
- [x] **V2-03D - Snapshot, save, export, and recover.** Keep explicit Save/Save As, Export Image, and recovery separate, with independent progress and checkpoints. Save the captured document revision without needing a loaded editor, and use the writer ownership from V2-03A. Inject a replacement failure to prove the prior valid package survives; the current writer deletes it before moving the new archive. Preserve `.mcm` format, exact calibration, and legacy defaults. For annotated exports, define how the renderer and size estimate use the captured snapshot and export options. The live WPF renderer changes layer visibility and transforms; reuse it only through a projection that does not read or mutate the live editor. Preserve the reference image-only and annotated outputs from milestone 00.
- [x] **V2-03E - Coordinate open and close.** Route file picker, recents, paste, drag/drop, sample, Explorer `.mcm`, and the packaged Share target through one open pipeline. Apply the identity and writer policy from V2-03A to cold and warm activation. Define dirty prompts, canceled and discarded closes, and recovery behavior for individual tabs, close-all, and app shutdown. A failed or canceled open must not reset the existing document; a failed or canceled save must never dismiss a document.

## Test to know

- [ ] **V2-03-T1 - Is saved geometry independent of the viewport?** After V2-03B, run the geometry check below. Stop before moving history and persistence onto the new state model.
- [ ] **V2-03-T2 - Can two sessions save, export, and finish work independently?** After V2-03D, run the history, export, save, and recovery checks below using two real sessions without relying on AvalonDock. Stop before wiring the open and close entry points.
- [ ] **V2-03-T3 - Are open and close safe through every entry point?** After V2-03E, run the activation, identity, and close checks below. Exercise the activation coordinator with Explorer and Share requests; repeat from an installed artifact in milestone 05. Stop before hosting real tabs in milestone 04.

### Required tests

| Checkpoint | Scenario | Expected result |
|---|---|---|
| V2-03-T1 | Open the non-uniformly resized v1 fixture, change viewport size and zoom, then detach the view and take a snapshot | Grid basis, scale/units, measurements, and overlay positions match the fixture before and after detaching. Viewport changes alone do not change the document revision. |
| V2-03-T2 | Start slow work on A, switch to B, then complete A | A's result, busy state, and history update only A. A close or incompatible newer revision cannot revive stale work. |
| V2-03-T2 | Edit both documents and undo or redo with each active | Only the intended session changes, even after its previous view is detached. |
| V2-03-T2 | Start saving A, change only its calibration units, then finish the earlier save | The file and checkpoint reflect the earlier revision; the new units still show as unsaved. B is unaffected. |
| V2-03-T2 | Capture an export for A, switch to B and detach A before rendering | The export and size estimate work from A's captured revision and settings without a mounted editor. The image and selected overlay layers align with the references, and the export does not advance A's project save checkpoint. |
| V2-03-T2 | Autosave a dirty, inactive A | Recovery finds A's snapshot without changing the explicit `.mcm` or manual save checkpoint. |
| V2-03-T2 | Inject a replacement failure for an existing explicit save and an existing recovery snapshot | Each unsuccessful overwrite leaves the prior valid file intact. A failed manual save does not advance its checkpoint. |
| V2-03-T2 | Open an older project, save it, and reopen it in v1 and v2 | Original schema, expected image, units, and geometry are preserved. |
| V2-03-T3 | Open the same path again, open a distinct copy with the same project ID, and exercise Save As and recents | Each open follows the V2-03A policy. No admitted session overwrites another's recovery, and unrelated projects with the same display name remain distinguishable after restart. |
| V2-03-T3 | Submit Explorer and Share requests with an editor already running | Requests open in the intended workspace or safely use separate writers, as decided in V2-03A. No recovery snapshot or recents update is lost. |
| V2-03-T3 | Fail or cancel an open with a dirty document active | The active document, edits, and history remain intact. |
| V2-03-T3 | Cancel a close, fail a save during close, or cancel Save As; then try close-all | The affected session stays usable and dirty; the prior valid file survives. Close-all cannot bypass per-document protections. |
| V2-03-T3 | Close A with pending work or history files | Work is settled or safely canceled before cleanup; files still used by B or an export remain valid. |

## Exit gate

V2-03-T1 through V2-03-T3 pass before the v2 UI hosts real tabs. Saving, export, and autosave do not depend on a mounted editor. Existing recent projects and recoveries still open cleanly. Record any intentionally changed save/open semantics and the evidence supporting them for the next milestone.

**Handoff:** `EditorDocumentSession` owns detached DTO snapshots, image and document revisions, history, scratch images, and separate explicit-save and recovery checkpoints. The `.mcm` archive still uses `metadata.json`, `measurements.json`, and `image.jpg`. Explicit writes stage beside the destination and atomically replace it. Export pins a snapshot and renders a detached WPF projection, including the size estimate; it does not mark the project saved.

In the workspace, a normalized source or saved path activates the existing tab; a distinct copy with the same project ID gets another session. Save As reserves its destination while the write is pending. V2-R10 supersedes the earlier activation decision: Explorer, command-line paths, and packaged Share forward to the running workspace for the same Windows user and session. The legacy opt-out still launches its own window. Recovery slots remain isolated by owner; explicit saves use a per-path named mutex and a disk stamp check. Cached recoveries, including legacy recents, open as unsaved projects; workspace-owned copies are cleared only after an explicit save or approved discard. Close does not dispose a session while work is pending. Cancel during app exit leaves all tabs open; Close All removes approved tabs as it goes.

All 47 tests passed at the session checkpoint. The later suite adds concurrent save-path reservation, recovery cleanup, and a realized-size/zoom change that leaves the fixture's saved basis and revision intact. Tests check all four detached export layer combinations and injected write failure for both checkpoints. **V2-03B is partial:** the committed state is detached and independent of the viewport, but edits to the existing tools are still captured from their controls at commit boundaries rather than updating a model-first tool representation. The remaining desktop export alignment and installed Explorer/Share checks are open.
