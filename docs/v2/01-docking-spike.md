# 01 - AvalonDock and ribbon spike

[Roadmap](README.md) | [Workspace design](workspace-design.md) | [Next: editor extraction](02-editor-extraction.md)

**Prerequisites:** None; the baseline can run in parallel. Decisions from this spike are required before the production workspace is built.

**Scope:** Prove integration in a small WPF-UI prototype with disposable documents. Do not reorganize the production `MainWindow` or make the preview the default.

## Starting point

[`Dirkster.AvalonDock` 5.1.0](https://github.com/Dirkster99/AvalonDock/releases/tag/v5.1.0) is a candidate, not an installed dependency. The [tagged source](https://github.com/Dirkster99/AvalonDock/blob/v5.1.0/source/Directory.Build.props) targets .NET 10 Windows, and the repo is [MS-PL licensed](https://github.com/Dirkster99/AvalonDock/blob/v5.1.0/LICENSE). Start with `Dirkster.AvalonDock` and the separate `Dirkster.AvalonDock.Serializer.Xml` package at the same version. Evaluate `Dirkster.AvalonDock.Themes.Arc` if helpful; do not adopt the optional MVVM or DI packages unless the spike shows a concrete benefit. Review the [upstream v5 migration notes](https://github.com/Dirkster99/AvalonDock/blob/v5.1.0/docs/migration/breaking-changes.md) rather than copying v4 examples.

## Implementation checklist

- [ ] **V2-01A - Prove document and pane hosting.** Bind `DocumentsSource` and `AnchorablesSource` for two test documents and multiple tool panes. Reorder documents and resize, tab-group, auto-hide, float, and redock panes to different edges. Verify activation when a pane or floating host takes focus. Try split groups and floating documents; explicitly record which are safe enough to ship.
- [ ] **V2-01B - Prove close and input ownership.** Exercise cancelable close, including an asynchronously approved close after canceling the first docking request. Confirm a pane close does not close a document and a document view can detach and reattach without duplicated instances or handlers. Try commands from both docked and floating content, file-dialog ownership and modality, keyboard focus, and nested WPF input controls. Include Windows scaling and mixed-DPI monitor changes.
- [ ] **V2-01C - Prove layout persistence and recovery.** Use stable placeholder pane IDs. Restore docked, hidden, auto-hidden, and floating pane states across restarts without restoring or duplicating documents from stale layout entries. Test an unknown pane ID, a newly introduced pane, malformed or incompatible data, an off-screen float, and a disconnected monitor. Reset layout with open documents, and confirm the same sessions and selection remain.
- [ ] **V2-01D - Choose ribbon and theme integration.** Compare a compact WPF ribbon using current styles with a dedicated ribbon control. Check keyboard navigation/key tips, labels, group overflow, and narrow widths, along with WPF-UI chrome, focus cues, high contrast, and a floating pane's appearance. Verify the proposed dependency set in representative Windows publish output, not just a local XAML designer.

## Test to know

- [ ] **V2-01-T1 - Can the dock host preserve app-owned activation and lifetime?** After V2-01D, run the published prototype on Windows with two disposable documents. Switch tabs with a floating inspector focused, cancel a close and then approve one asynchronously, and verify one document closes exactly once. Restart and restore a saved layout; restore must not create documents. Reopen both documents and reset the layout; reset must not replace sessions or change selection. Record which split/floating document features passed or are excluded. Stop before committing the production workspace to the package and ribbon choices.

## Exit gate

V2-01-T1 passes for the required document tabs and movable tool panes. Record a decision on the pin/package set, license/packaging implications, pane theme, ribbon approach, activation bridge, serializer and fallback, and support for split/floating documents. Note what was verified on a real Windows desktop and what still needs release verification.

**Handoff:** Not started. Record prototype location or reproduction instructions, exact dependency versions, the go/no-go for split/floating documents, and unresolved runtime issues here.
