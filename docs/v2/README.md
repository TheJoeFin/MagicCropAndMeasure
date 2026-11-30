# Magick Crop & Measure v2 roadmap

V2 replaces the tabbed sidebar with a ribbon at the top, a tool rail on the left, image and project tabs in the center, and movable inspectors on the right. Keep WPF, WPF-UI, and the current imaging and measurement engines. Use [Dirkster99/AvalonDock](https://github.com/Dirkster99/AvalonDock) for document tabs and dockable panes, not as the owner of the editor or its data.

The goal is to make the canvas the center of the app: find a command in the ribbon, pick a tool in the rail, and inspect its settings without changing what the tool does. The architecture goal is just as important: an inactive document should still be able to save, finish an operation, or be closed safely without reading another document's controls.

## Implementation order

| Milestone | What it delivers | Prerequisite |
|---|---|---|
| [00 - Baseline and inventory](00-baseline.md) | A feature map, compatibility fixtures, and a baseline for detecting regressions | None |
| [01 - AvalonDock and ribbon spike](01-docking-spike.md) | Evidence and decisions on docking, focus, layout restore, theme, and ribbon | None; can run alongside 00 |
| [02 - Extract the single-document editor](02-editor-extraction.md) | The existing shell running an independently hosted editor and explicit tools | 00 |
| [03 - Establish document lifetime](03-document-lifetime.md) | Independent documents, history, async operations, and persistence | 02 |
| [04 - Deliver the v2 workspace](04-workspace.md) | The ribbon, rail, document tabs, and movable panes behind a preview switch | 01 and 03 |
| [Review fixes (V2-R)](review-fixes.md) | Crash, recovery, performance, and UX fixes from the 2026-11-28 review of the default-on workspace; P0 lands before V2-05-T1 | 04 implementation |
| [05 - Harden, preview, and cut over](05-release.md) | Verified compatibility, real-world feedback, and a safe transition off the old shell | 04 |

Read the [workspace design and architecture](workspace-design.md) before implementing a milestone. It defines what each surface owns, which state belongs to a document, and which contracts must survive the refresh.

The [whole-app coverage plan](coverage.md) tracks automated evidence and remaining workflow, platform, and release checks. The [workflow review](workflow-review.md) counts the steps in the main photo-to-output scenarios and lists the remaining usability findings.

## How to resume in a new session

1. Pick one unchecked task whose prerequisites are met. Refer to it by ID, for example: `Implement V2-00A from docs\v2\00-baseline.md only.` Tasks are ordered within a milestone unless the document says otherwise. Do not start implementation from this roadmap alone.
2. Read the selected task, its milestone's **Test to know** checkpoints, and any earlier evidence or decisions it references. Verify repository pointers against the current tree. Record decisions that affect later work in the milestone that owns them.
3. Keep the change reviewable. A preparatory refactor must preserve behavior; a user-visible change should say what's changing and why. Add focused verification to the PR or handoff. Do not mark checks that were not run.
4. Update the selected task's checkbox and the milestone's handoff with the relevant evidence, unresolved decisions, and next unblocked task. A milestone is complete only when its exit gate is met. Leave unrelated tasks and the old shell alone.

## Test to know: stop and validate

When a `V2-xx-Tn` checkpoint is reached, stop implementation and run the named check before starting the work it gates. If it needs a manual Windows run, hand off the exact steps and wait for the result. A failed or unrun check leaves the checkpoint open and dependent work blocked; unrelated work such as the docking spike can still proceed.

Record the checkpoint ID, build or commit, fixture and environment, commands or repro steps, expected vs. actual result, and next unblocked task in the milestone handoff. Mark the checkpoint only once the required checks pass. If a check fails, fix the issue or revisit the design, then rerun it before resuming.

## First end-to-end demo

Run this as [V2-04-T1](04-workspace.md#test-to-know) using the [desktop test plan](review-fixes-test-plan.md). Open a photo and an existing `.mcm` in separate tabs. Add a calibrated distance measurement to one, float Measurements, and switch tabs and back. Undo and redo the measurement in its own tab; the other tab should not change. Save that project and reopen it to check the measurement and units. Restart and verify that the pane layout is restored without reopening stale document entries.

## Release scope

V2 must preserve existing image, transform, measurement, construction, and markup workflows; old `.mcm` files and recents; and Explorer and Windows Share entry points. Multiple independently editable tabs and movable tool panes are required. Floating document windows and split document groups are gated by the docking spike and later verification. Camera and Overlay Mode each need a recorded release decision before porting the welcome and import paths.

Not part of this release: a UI framework migration, a new `.mcm` format, a rewrite of image-processing or geometry algorithms, Photoshop-style layers, a plugin SDK, or multiple independent workspaces. Revisit those separately once the new workspace is stable.
