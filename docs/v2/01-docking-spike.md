# 01 - AvalonDock and ribbon spike

[Roadmap](README.md) | [Workspace design](workspace-design.md) | [Next: editor extraction](02-editor-extraction.md)

**Prerequisites:** None; the baseline can run in parallel. Decisions from this spike are required before the production workspace is built.

**Scope:** Prove integration in a small WPF-UI prototype with disposable documents. Do not reorganize the production `MainWindow` or make the preview the default.

## Starting point

[`Dirkster.AvalonDock` 5.1.0](https://github.com/Dirkster99/AvalonDock/releases/tag/v5.1.0) is a candidate, not an installed dependency. The [tagged source](https://github.com/Dirkster99/AvalonDock/blob/v5.1.0/source/Directory.Build.props) targets .NET 10 Windows, and the repo is [MS-PL licensed](https://github.com/Dirkster99/AvalonDock/blob/v5.1.0/LICENSE). Start with `Dirkster.AvalonDock` and the separate `Dirkster.AvalonDock.Serializer.Xml` package at the same version. Evaluate `Dirkster.AvalonDock.Themes.Arc` if helpful; do not adopt the optional MVVM or DI packages unless the spike shows a concrete benefit. Review the [upstream v5 migration notes](https://github.com/Dirkster99/AvalonDock/blob/v5.1.0/docs/migration/breaking-changes.md) rather than copying v4 examples.

## Implementation checklist

- [x] **V2-01A - Decide document and pane hosting.** One reorderable document group and movable tool panes. Split and floating documents are excluded.
- [x] **V2-01B - Decide close and input ownership.** The app owns tab lifetime, preserves selection when focus moves to a pane, and approves docking close requests asynchronously.
- [x] **V2-01C - Decide layout persistence and recovery.** Versioned pane-only XML, stable pane IDs, and a safe default layout on invalid files.
- [x] **V2-01D - Decide command chrome and theme.** Compact WPF-UI menus and tool rail rather than WPF Ribbon; Arc Light/Dark and stock dock styling for High Contrast.

## Test to know

- [x] **V2-01-T1 - Can the dock host preserve app-owned activation and lifetime?** After V2-01D, run the published prototype on Windows with two disposable documents. Switch tabs with a floating inspector focused, cancel a close and then approve one asynchronously, and verify one document closes exactly once. Restart and restore a saved layout; restore must not create documents. Reopen both documents and reset the layout; reset must not replace sessions or change selection. Record which split/floating document features passed or are excluded. Stop before committing the production workspace to the package and ribbon choices.

## Exit gate

V2-01-T1 passes for the required document tabs and movable tool panes. Record a decision on the pin/package set, license/packaging implications, pane theme, ribbon approach, activation bridge, serializer and fallback, and support for split/floating documents. Note what was verified on a real Windows desktop and what still needs release verification.

## Handoff

**Status:** V2-01-T1 passed based on the user's prototype desktop report on 2026-11-27. The report did not specify architecture, scales, or individual checks. V2-R19 retired the prototype source and tests after the decisions shipped in `WorkspaceDockHost` and `WorkspaceShell`; the checklist above records design closure, not release verification.

| Decision | Production choice |
|---|---|
| Packages and licensing | `Dirkster.AvalonDock`, `Dirkster.AvalonDock.Serializer.Xml`, and `Dirkster.AvalonDock.Themes.Arc` **5.1.0**, with transitive `Dirkster.AvalonDock.Core` **5.1.0** and `WPF-UI` **4.3.0**. No AvalonDock MVVM or DI packages. Check MS-PL and MIT license/notice placement in the production MSIX. |
| Activation and close | Map AvalonDock's active document back to an app-owned session; ignore pane or null activation. Cancel docking's synchronous close request, ask asynchronously, then remove only the approved session from `DocumentsSource`. Reassert selection on the new dock model after replacing a layout, even if AvalonDock's `ActiveContent` still points at the same session. Use the command's visual host to own dialogs independently of the active session. |
| Serialization and fallback | Use versioned, pane-only XML. Bind known pane IDs back to live pane slots; drop duplicate, unknown, and stale document entries. Register panes missing from the file at the default right dock. Fall back to defaults on invalid data without replacing the open sessions or overwriting the bad file. AvalonDock handles positioning floats on the nearest connected monitor; verify that on hardware. |
| Ribbon and theme | Compact WPF-UI menus, access keys, tool rail and options strip. Arc Light/Dark with the stock dock theme for High Contrast. The fallback is not a contrast sign-off. |
| Optional document modes | **No-go for the initial workspace.** Split and floating documents were tried only in the prototype. Document placement is not saved; Reset returns to one group. Floating tool panes are supported. |

### Build and test evidence

Windows 11 ARM64 (build 26300), .NET SDK 10.0.404, Release build from the `v2` working tree based on `6a49e62`. All 34 repository tests passed, including three STA tests that use real AvalonDock layout models without showing the spike. They verify cancellation, duplicate close requests, switching selection before approval, hidden/auto-hidden/floating pane state round-trips, rejection of stale document and unknown/duplicate pane entries, registration of a missing pane, fallback, and reuse of the selected session and editor after reset.

Both self-contained builds (`win-arm64` and `win-x64`) were inspected for the pinned docking assemblies, WPF Ribbon, licenses, and the embedded `PerMonitorV2` manifest. The automated checks did not launch the published executables. Mixed-DPI and disconnected-monitor recovery, dialog ownership, high contrast, and ribbon behavior still need explicit verification.

**V2-01A update, 2026-11-28:** Three new STA tests use the pinned AvalonDock models without showing a window. They verify that Next Document follows reordered tabs rather than source order; an inspector can be regrouped on the left, floated, redocked, and auto-hidden without changing its slot or replacing the app's active document; and a split or floating document can remount its original editor with its own notes intact. The model tests do not verify native drag/drop or keyboard focus. Split and floating documents remain excluded from the initial workspace.

On Windows 11 ARM64 (build 26300), .NET SDK 10.0.404, all **40 tests** passed, including six docking tests. The refreshed self-contained ARM64 spike was published to `bld\DockingSpike\hosting-win-arm64` and checked for the executable, docking assemblies, WPF Ribbon, and license files. It was not launched. **V2-01A remains open** until the Hosting sweep below is recorded from the desktop; attach the before/after snapshots and the per-mode observations. This work does not change the V2-00C/V2-00-T1 gate for editor extraction.

**Retirement verification:** `WorkspaceShellTests` exercise production tab order, dock-originated and canceled close, pane identity, hidden/auto-hidden/floating round-trips, stale/duplicate pane removal, off-screen bounds, and malformed, unsupported-version, and missing-document-area fallback. Split/floating document tests were not ported because those modes are not shipped. The remaining real-desktop and MSIX checks (including mixed-DPI, focus, and contrast) now live in the [review fixes test plan](review-fixes-test-plan.md).
