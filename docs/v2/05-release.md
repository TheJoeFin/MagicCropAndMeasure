# 05 - Harden, preview, and cut over

[Roadmap](README.md) | [Workspace design](workspace-design.md)

**Prerequisite:** [04 - V2 workspace](04-workspace.md).

**Scope:** Establish everyday reliability, verify existing user data and distribution paths, then replace the old shell. Do not use preview feedback as a reason to expand v2's core scope.

## Implementation checklist

- [ ] **V2-05A - Close the compatibility and isolation matrix.** Extend the existing MSTest suite for document isolation, activation/command routing, dirty checkpoints, close/cancel, failed replacement, and v1 `.mcm` round-trips. Include calibration-only changes during a save, recovery for same-ID project copies, and the non-uniformly resized v1 fixture. Test that representative v2 saves open in v1 with the expected content and that annotated exports match the baseline. Verify settings, recent projects, and recovery survive the upgrade; verify the preview opt-out does not lose them.
- [ ] **V2-05B - Verify WPF interaction and resource lifetime.** On real Windows, exercise docked, auto-hidden, and floated panes; keyboard navigation and focused text controls; dialog ownership; DPI and monitor changes; high contrast and narrow windows; and geometry precision while zoomed or resized. Repeatedly open, switch, close, and dock documents. Check retained views, images, handlers, mouse capture, and temp files against the baseline. Verify budgets for startup, large-image edits, and tab switching.
- [ ] **V2-05C - Verify published and packaged paths.** Start from the existing [PR CI](../../.github/workflows/pr-ci.yml) and [release workflow](../../.github/workflows/release.yml). Verify x64 and ARM64 published builds, then the Store/MSIX path. Test Explorer `.mcm` association and Windows Share from a cold start and with the installed app already running. Verify recovery and recents survive the tested activation policy. If Camera is retained, test capture and cancel in the installed build with an available camera. Check that the selected AvalonDock theme and serializer load in the published output.
- [ ] **V2-05D - Preview, triage, and default on.** Provide a simple preview opt-out and explain how to reset layout or recover a document. Triage issues with emphasis on data loss, cross-document edits, focus, slow operations, and workflow parity. Pause at V2-05-T2 before making v2 the default.
- [ ] **V2-05E - Retire the old shell.** Once adoption and parity are established and the default-on build has passed an opt-out and upgrade check, remove the legacy shell, preview-only toggles no longer needed, and transitional view adapters in a separate change. Keep compatibility readers, recovery data, and app settings. Retest the entry points and rollback/upgrade scenarios that matter after removal.

## Release matrix

| Risk | Evidence needed |
|---|---|
| Editing or saving the wrong project | Switch tabs during an async edit and save; verify command focus and completion are scoped to the intended session, with floating panes both focused and unfocused. |
| Losing edits or invalidating saved geometry | Failed/canceled saves, calibration-only edits during a save, shutdown/close-all, same-ID recovery, v1/v2 compatibility, and annotated exports at several viewport sizes. |
| Unusable layout or input after a move | Keyboard-only workflow, text focus, floating window focus and ownership, restart, corrupt layout fallback, disconnected monitor, and Reset Workspace with open sessions. |
| Gradual slowdown or growing storage | Repeat open/switch/close with large images, inspect resource and temp-file lifetime, compare to the baseline budgets, and confirm no temp cleanup removes a user's original. |
| Works locally but not as shipped | x64 and ARM64 publish smoke checks and installed/MSIX cold and warm activation; Camera if retained. Exercise retained Overlay Mode in the shipped shell. Document environment, commands, results, and what was not exercised. |

## Test to know

- [ ] **V2-05-T1 - Is the installed build ready for preview users?** After V2-05C, run the release matrix on the published artifacts. From an installed v1 profile with representative projects and recovery, upgrade to the preview and try cold and warm Explorer/Share activation. Check retained welcome paths on their supported builds. Stop before distributing the preview if the compatibility, isolation, or packaged path checks have not passed.
- [ ] **V2-05-T2 - Is it safe to make v2 the default?** During V2-05D, pause after preview triage and before changing the default. Check the release gate against real preview workflows, rerun failed scenarios on the candidate build, and confirm opt-out preserves projects, recents, and recovery. Do not flip the default with unresolved data-loss or cross-document bugs.
- [ ] **V2-05-T3 - Did removing the old shell preserve data and entry points?** After V2-05E, rerun upgrade, recovery, v1 project open/save, and installed activation smoke checks on the removal build. Stop before marking retirement complete; compare the results with the default-on build.

## Release gate

No known data-loss or cross-document bugs. Existing projects, recents, and settings survive an update. Core tools are discoverable and usable by keyboard, standard input paths remain intact, and published builds pass the supported platform checks. Preview issues have been resolved or explicitly accepted with evidence. Keep the opt-out until that gate is met; don't maintain two shells indefinitely. Milestone 05 is complete only after V2-05-T3 passes on the build without the legacy shell.

**Handoff:** The workspace is enabled by default in the local build at the user's request. The [legacy opt-out](04-workspace.md#handoff) remains available. This is not a release sign-off: the installed-build, compatibility, desktop, and legacy retirement checks are still open.

**V2-05A progress (2026-12-09, partial; box stays open):** `CompatibilityMatrixTests` adds three checks: a calibration-only (scale) edit during a save stays dirty and is not in the saved file; two copies of one project (same project ID) keep separate recovery files and forgetting one leaves the other; and a workspace save of the non-uniformly resized v1 fixture has the v1 members, a JPEG image entry, and loads through the v1 reader (`LoadFromFileAsync`) with the 497x257 grid, `Stretch.Fill`, units, and every overlay type intact. Already covered elsewhere: document isolation and history, close/cancel, failed replacement, duplicate paths, and v1 fixture round-trips. **Still open:** a save opened by the real v1 build (the in-process v1 reader is not the v1 app), annotated exports compared with a baseline (only layer-combination and cache behavior are tested), and upgrade checks that settings, recents and recovery survive an installed-build update and the preview opt-out. These need an installed v1 build or a recorded baseline.

**V2-05C activation evidence:** V2-R10 adds same-user, same-session workspace forwarding. Automated ARM64 tests cover multiple file arguments, opt-out selection, deduplication, and a same-user pipe round-trip. The [desktop activation matrix](review-fixes-test-plan.md#4-published-and-installed-activation-v2-05c) is pending for actual Explorer, Photos Share, foreground activation, and the legacy opt-out. The [resource comparison](review-fixes-test-plan.md#2-resource-and-timing-comparison-v2-r-t2) supplies the evidence for V2-05B budgets; do not adopt budgets before collecting it.
