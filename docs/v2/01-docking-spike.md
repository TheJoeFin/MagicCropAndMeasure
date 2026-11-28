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

- [x] **V2-01-T1 - Can the dock host preserve app-owned activation and lifetime?** After V2-01D, run the published prototype on Windows with two disposable documents. Switch tabs with a floating inspector focused, cancel a close and then approve one asynchronously, and verify one document closes exactly once. Restart and restore a saved layout; restore must not create documents. Reopen both documents and reset the layout; reset must not replace sessions or change selection. Record which split/floating document features passed or are excluded. Stop before committing the production workspace to the package and ribbon choices.

## Exit gate

V2-01-T1 passes for the required document tabs and movable tool panes. Record a decision on the pin/package set, license/packaging implications, pane theme, ribbon approach, activation bridge, serializer and fallback, and support for split/floating documents. Note what was verified on a real Windows desktop and what still needs release verification.

## Handoff

**Status:** V2-01-T1 passed based on the user's desktop report on 2026-11-27: the [standalone prototype](../../spikes/Docking/MagickCrop.DockingSpike.csproj) test looked good. The report did not specify the runtime architecture, monitor scales, or individual checklist results, so the broader implementation checks are not marked complete. No changes were made to the production app or MSIX project.

| Decision | Spike recommendation |
|---|---|
| Packages and licensing | Candidate pin: `Dirkster.AvalonDock`, `Dirkster.AvalonDock.Serializer.Xml`, and `Dirkster.AvalonDock.Themes.Arc` **5.1.0**, with transitive `Dirkster.AvalonDock.Core` **5.1.0** and the app's `WPF-UI` **4.3.0**. No AvalonDock MVVM or DI packages. The AvalonDock packages carry the same MS-PL license; the publish includes that license and WPF-UI's MIT license and notices. Check production MSIX payloads and notice placement before distributing the workspace. |
| Activation and close | Map AvalonDock's active document back to an app-owned session; ignore pane or null activation. Cancel docking's synchronous close request, ask asynchronously, then remove only the approved session from `DocumentsSource`. Reassert selection on the new dock model after replacing a layout, even if AvalonDock's `ActiveContent` still points at the same session. Use the command's visual host to own dialogs independently of the active session. |
| Serialization and fallback | Use versioned, pane-only XML. Bind known pane IDs back to live pane slots; drop duplicate, unknown, and stale document entries. Register panes missing from the file at the default right dock. Fall back to defaults on invalid data without replacing the open sessions or overwriting the bad file. AvalonDock handles positioning floats on the nearest connected monitor; verify that on hardware. |
| Ribbon and theme | Prefer the compact WPF-UI button toolbar provisionally for lower height and style consistency. The framework-supplied WPF Ribbon is the reference for real Alt key tips and group collapse; it adds no NuGet dependency. Compare it with the compact toolbar's access keys and item overflow before choosing. Try Arc Light/Dark in regular contrast and AvalonDock's stock theme in high contrast; the stock fallback is not a high-contrast sign-off. |
| Optional document modes | **No-go for the initial workspace** until separately verified. Split groups and floating documents are enabled only in the prototype for comparison. Document placement is not saved; reset deliberately returns to one group. Ordinary floating tool panes are required, not optional. |

### Build and test evidence

Windows 11 ARM64 (build 26300), .NET SDK 10.0.404, Release build from the `v2` working tree based on `6a49e62`. All 34 repository tests passed, including three STA tests that use real AvalonDock layout models without showing the spike. They verify cancellation, duplicate close requests, switching selection before approval, hidden/auto-hidden/floating pane state round-trips, rejection of stale document and unknown/duplicate pane entries, registration of a missing pane, fallback, and reuse of the selected session and editor after reset.

Both self-contained builds (`win-arm64` and `win-x64`) were inspected for the pinned docking assemblies, WPF Ribbon, licenses, and the embedded `PerMonitorV2` manifest. The automated checks did not launch the published executables. Mixed-DPI and disconnected-monitor recovery, dialog ownership, high contrast, and ribbon behavior still need explicit verification.

**V2-01A update, 2026-11-28:** Three new STA tests use the pinned AvalonDock models without showing a window. They verify that Next Document follows reordered tabs rather than source order; an inspector can be regrouped on the left, floated, redocked, and auto-hidden without changing its slot or replacing the app's active document; and a split or floating document can remount its original editor with its own notes intact. The model tests do not verify native drag/drop or keyboard focus. Split and floating documents remain excluded from the initial workspace.

On Windows 11 ARM64 (build 26300), .NET SDK 10.0.404, all **40 tests** passed, including six docking tests. The refreshed self-contained ARM64 spike was published to `bld\DockingSpike\hosting-win-arm64` and checked for the executable, docking assemblies, WPF Ribbon, and license files. It was not launched. **V2-01A remains open** until the Hosting sweep below is recorded from the desktop; attach the before/after snapshots and the per-mode observations. This work does not change the V2-00C/V2-00-T1 gate for editor extraction.

```powershell
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=ARM64 # use x64 on x64
$rid = 'win-arm64' # use 'win-x64' on x64
dotnet publish .\spikes\Docking\MagickCrop.DockingSpike.csproj -c Release -r $rid --self-contained -o ".\bld\DockingSpike\hosting-$rid"
& ".\bld\DockingSpike\hosting-$rid\MagickCrop.DockingSpike.exe"
```

### Desktop pass for V2-01-T1

Use the two fixtures from **Documents > Open test pair**. The status shows the active title and open/closed counts; each editor shows a session ID and has its own editable notes.

1. **Hosting:** Open Photo A and Plan B, type distinct notes, and drag to reorder the tabs. Capture before and after with **Workspace > Copy hosting snapshot** or **F9**; tab order should change without changing either session ID or note. Resize the inspectors; move one to another edge, group it with another pane, auto-hide it, float it, and redock it. Compare the pane ID and placement in the snapshots. While a floating inspector has focus, press **F9**: dock activation may show the pane or no content, but app activation should still identify the previously selected document. Press **F8**, then **Ctrl+Tab** and **F8**; only the newly selected session should receive the second probe. Read the probe result before copying another snapshot. The snapshot reports the dock model only and contains no note text or file paths. Separately try each split orientation and a floating document; record selection, notes, close/cancel, and redock results per mode. Those modes remain comparison-only even if the model checks pass.
2. **Close and input:** Close a pane without changing the open count. Edit a pane text box and use **Ctrl+Z**; open its combo box and navigate by keyboard. Use **Pick file...** from the shell and a floating pane; verify modality and that focus returns to the named owner. Request a document close and cancel (`Open: 2`, `Closed: 0`). Request it again, switch to the other tab before approving, and approve (`Open: 1`, `Closed: 1`, the other session still active). Reopen the pair and confirm the surviving editor keeps its notes.
3. **Restart and reset:** Leave one pane docked, one hidden, one auto-hidden, and one floating. Use **Workspace > Save layout**, exit, and restart: all four pane states should return, with `Open: 0`. Open the pair, note the selected session ID, and use **Reset workspace**: the default panes and one tab group should return with both session IDs, their notes, and selection unchanged.
4. **Fallback and monitors:** Work only with the disposable `%LOCALAPPDATA%\MagickCrop.DockingSpike\layout-v1.xml`. In a saved file, rename a pane's `ContentId` to `retired-probe`, then restore; the unknown entry stays gone and the missing pane is added at the default dock. Malformed XML and a valid envelope with `version="99"` must each report fallback, preserve open sessions, and leave the file alone. Drag a floating pane between monitors with different scales, save it on the second monitor, and restart after disconnecting that monitor; it must still be reachable. For an explicit off-screen case, edit the saved float group's `FloatingLeft` and `FloatingTop` to `100000`, then restore and check reachability.
5. **Ribbon and contrast:** Compare both modes at the default width and near 420 DIP. Check visible focus, labels, Tab/arrow navigation, compact access keys and toolbar overflow, and native Alt key tips and group collapse. With an inspector floating, compare Arc and stock in Windows light/dark modes and check the stock fallback under a Windows contrast theme. All required commands must remain reachable without a mouse.

V2-01-T1 no longer blocks V2-04. Record the remaining desktop evidence and finalize the ribbon and pane theme before committing the production workspace to them. V2-03 is still a prerequisite for V2-04.
