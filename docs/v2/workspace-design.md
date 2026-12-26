# V2 workspace design and architecture

[Back to the roadmap](README.md)

## Workspace and interaction

```text
+----------------------------------------------------------------------+
| Title bar                                                            |
| File Transform Image Measure Markup View  Open Save Export Undo Redo  |
| Active tool options                                  Apply   Cancel |
+--------+------------------------------------------+------------------+
| Tool   | Photo A*     Plan B.mcm     Scan C        | Measurements     |
| rail   +------------------------------------------+                  |
|        |             Image + overlays             +------------------+
|        |                                          | Navigator /      |
|        |                                          | Histogram        |
+--------+------------------------------------------+------------------+
| Image dimensions | cursor position | calibration | zoom | progress  |
+----------------------------------------------------------------------+
```

**The command bar runs commands, the rail selects the next canvas gesture, and panes show or edit context.** The same tool can stay active while the user opens a menu, inspects settings, or moves a pane. A command that intentionally enters a canvas tool does so explicitly. The active tool, selection, and enabled states come from the editor, not from checked buttons or visible panes.

| Surface | Contents |
|---|---|
| **File menu** | Open/import, save project, save as, export image, share, and destination-folder actions. Open, save, export, undo, and redo also have visible icon shortcuts. |
| **Transform menu** | Rotate, flip, resize, crop, and correction commands. |
| **Image menu** | Adjustments, effects, local adjustment actions, and lens correction. |
| **Measure and Markup menus** | Calibration, visibility, selection, measurement actions, and markup styles and actions. |
| **View menu** | Fit/actual size, pane visibility, and Reset Workspace. |
| **Left tool rail** | Select/Pan, crop and perspective handles, measurement and construction tools, pen/highlighter, shape/text, and region or point pickers. Each group unfolds into one-click tiles when the rail has room for all of it, in the order Transform, Shapes, Markup, Pickers, Construction. A group that does not fit stays a split button whose flyout lists every choice. A selected split button opens its flyout when clicked again. By default the rail is a wider scrolling list that shows every tool by name with its shortcut, under a heading for each group. The toggle under the rail, or **View > Show tool labels**, switches between the list and icons, and the choice is remembered. Below 633 DIP the window keeps the icon rail, so the list never leaves the documents less room than the icon rail does at the 460 DIP minimum. |
| **Document area** | One image or project per tab, with title, dirty indicator, and reorderable tabs. Show the existing welcome and recents experience when no document is open. |
| **Tool options strip** | Show the current editor's tool controls under the command bar. Keep Apply and Cancel in view and put larger choices in flyouts. |
| **Right-side panes** | Stack Histogram, Navigator, and Measure (calibration and selection), top to bottom, in one dock column by default. |
| **Status bar** | Image dimensions, pointer coordinates, scale/units, zoom, and operation progress. |

The command bar, tool options strip, and icon rail are fixed shell chrome. AvalonDock manages the central documents and movable panes. Users can resize panes, tab-group them, float them, auto-hide them, or redock them to another edge. When panes are stacked, Navigator and Histogram keep the height of their content and the Measure pane takes the remaining space. A pane that holds Measure as a tab is flexible too. At narrow widths, use pane auto-hide for more canvas space. Provide keyboard access, accessible names, visible focus, useful tooltips, and high-contrast behavior.

## Current dependencies that drive the order

| Existing dependency | Migration consequence |
|---|---|
| [`ToolsTabControl_SelectionChanged`](../../MagickCrop/MainWindow.xaml.cs#L7506) disables markup modes and changes canvas hit-testing. Construction stays interactive in both Measure and Transform. | Characterize and move this logic to an explicit tool controller before removing the old tabs. The legacy shell can continue to trigger the old behavior during the extraction. |
| [`IMainWindowView`](../../MagickCrop/ViewModels/IMainWindowView.cs) exposes a live WPF `Image` and its host window. [`UndoRedo`](../../MagickCrop/Models/UndoRedo.cs) includes items that retain live image, canvas, and overlay controls. Several controls call `Application.Current.MainWindow`. | A docked or floating editor needs an owning session, not a window lookup. Use a short-lived compatibility adapter during extraction; history and long-running work must not retain an editor view. |
| [`BuildCurrentPackage`](../../MagickCrop/MainWindow.xaml.cs#L5628) builds saved state from the visual tree, and the window runs the autosave timer. | Keep that path temporarily under the one-document shell. Before enabling real tabs, move save and recovery to model snapshots so inactive or undocked documents can be saved. |
| V1 [`loads saved grid dimensions and stretch`](../../MagickCrop/MainWindow.xaml.cs#L5818) before restoring overlays. [`RenderImageWithSelectedOverlays`](../../MagickCrop/MainWindow.xaml.cs#L1375) uses live controls and changes their visibility and transforms during export. | Establish the saved coordinate basis before migrating overlays. Render annotated exports and estimate their size from the initiating snapshot, not the live editor. |
| [`App.xaml.cs`](../../MagickCrop/App.xaml.cs) and [`WelcomeMessage`](../../MagickCrop/Controls/WelcomeMessage.xaml.cs) currently reach into the main window to open content. | Funnel open/import requests through the workspace, regardless of which surface or activation mode originated the request. |
| [`RecentProjectsManager`](../../MagickCrop/Services/RecentProjectsManager.cs) writes recovery archives keyed by project ID and rewrites a shared recents index. | Decide project-copy and Save As identity and who may write recovery and recents before implementing autosave. |

## Component ownership

Names are provisional. Establish the boundaries inside the current project before considering new assemblies or a dependency injection framework. Keep WPF code-behind where it handles genuinely view-specific behavior.

| Component | Owns | Does not own |
|---|---|---|
| `WorkspaceShell` and `WorkspaceViewModel` | Command bar, tool options host, rail, status bar, welcome screen, open sessions, active document, and application commands | Canvas gestures, project serialization, or image mutation |
| `AvalonDockHost` | Dock item mapping and activation/close bridging; pane registry, layout persistence integration, and theme | Authoritative active document, dirty state, or whether a project may close |
| `EditorDocumentSession` | Session ID, project/path identity, document and image revisions, image references, calibration, committed overlays, history, save checkpoints, and operation lifetime | Named XAML controls, a docking manager, or a host window |
| `EditorSurface` | WPF image, ink and overlay layers, viewport rendering, coordinate projection, hit-testing, input capture, and adorners | Save dialogs, file format, or another document's state |
| `ToolController` and feature modules | Tool activation, options, gesture/preview lifecycle, commit/cancel; feature code for Transform, Image, Measure/Construction, and Markup | Inferring tool state from menu or dock selection |
| Document and workspace services | Import/open, dialogs, export, package I/O, recovery, temp-file lifetime, recent projects, and workspace layout storage | Reading whichever document or canvas happens to have focus |

### State and command rules

- **Committed document state:** image revision, measurements and construction geometry, markup and ink, calibrated scale/units, and other fields currently saved by `.mcm`. A document revision covers changes to all of that state, including edits that leave the image unchanged. Use it for snapshot and dirty checkpoints. Preserve the v1 coordinate basis, scaling, and rounding; live viewport dimensions are not saved document geometry.
- **Per-document editor state:** zoom and pan, selected overlays, tool/options state where it needs to be restored, and any safely resumable preview. Fit or zoom is not an edit. A docked view can unload or reattach without erasing committed content or registering input twice.
- **Transient gesture state:** input capture, in-flight placement, drag state, and tool-specific preview. On deactivation, release capture and resolve incomplete gestures explicitly. Never silently commit a crop or half-placed measurement as a side effect of switching tabs or moving a pane.
- **Workspace preferences:** dock layout, tool pane visibility, theme/preferences, and app-level defaults. These are stored separately from project files and recovery. Closing a pane or focusing its floating window does not close or deselect the active document.
- **Command routing:** share command implementations across menus, the rail, and shortcuts. Respect focused text editing for input keys and undo/redo. Capture the target session and starting revision before an `await`. Apply results and progress only to that session, and settle or cancel work before it closes. Distinguish dialog ownership from the document being edited.

## Data and compatibility

Keep `.mcm` as the existing archive with `metadata.json`, `measurements.json`, and `image.jpg`. Keep the serialized contract, legacy defaults, scale/units, and overlay geometry compatible. Characterize image bytes and metadata as well as geometry; do not infer a format change from the archive member's file extension.

| Operation | Contract |
|---|---|
| **Open** | Recommended first-release policy: activate an already-open project and open a different image or project in a new tab. Distinguish the open target from the display title, temp image path, and recovery slot. Decide how normalized paths, project IDs, recents, and Save As interact and how warm Explorer/Share startup requests are handled before wiring recovery. Do not automatically reopen every file on startup. |
| **Save Project / Save As** | Writes a `.mcm` snapshot for the initiating document. Advance its manual save checkpoint only for the revision actually written. Cancellation or failure leaves the document open, dirty, and the prior saved file intact. |
| **Export Image** | Writes an image, not a project. Annotated output and its size estimate use the initiating document's captured state and export settings, even if its editor detaches. Preserve layer placement and distinguish ordinary export from transform apply-and-save. Export does not implicitly mark the project saved. |
| **Autosave / recovery** | Snapshots a document independently of tab activation. Keep its revision/checkpoint separate from manual save. Isolate recovery slots and coordinate recents writers across the supported activation paths. Never overwrite the explicit user save with recovery data. Surface actionable failures and keep English diagnostics. |
| **Close** | Route tab close, close-all, and application shutdown through app-owned close logic. A canceled or failed save must not tear down the session. Settle pending work and retain original/history/temp data until their final consumer releases it. |
| **Reset Workspace** | Restores pane defaults without changing any document, in-progress file operation, history, or active document. |

See the [docking spike](01-docking-spike.md) for what must be verified before depending on AvalonDock's behavior and the [release checklist](05-release.md) for compatibility gates.
