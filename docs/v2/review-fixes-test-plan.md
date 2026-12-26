# V2 review fixes: Windows desktop test plan

[Backlog and progress](review-fixes.md) | [V1 fixture values](00-baseline.md#v1-compatibility-fixtures) | [Release matrix](05-release.md#release-matrix)

Run in order. Record **Pass / Fail / Not run** per numbered case, the build or commit, Windows build and architecture, display scaling and monitor layout, and any screenshots, timings, or logs. Keep the desktop checkpoints open until the required cases pass. A crash, lost work, edit in the wrong tab, or unreadable essential control is a blocker.

Run the [automated desktop smoke suite](../../UiTests/README.md) first for repeatable workspace checks. Use this plan for the broader display, hardware, packaging, integration, and stress checks that the suite does not cover.

## Setup

Use a **disposable Windows user profile or VM**, particularly for the crash, recents, layout and installed-package tests. Close other Magick Crop instances. Do not use any real projects or delete the normal `%LOCALAPPDATA%\MagickCrop` folder. PowerShell 7, from the repository root:

```powershell
$platform = 'ARM64'                  # Use 'x64' on x64 Windows
$rid = 'win-' + $platform.ToLowerInvariant()
$suite = Join-Path (Get-Location).Path ('bld\v2-review-' + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory -Path $suite | Out-Null
Copy-Item .\MagickCrop.Tests\Fixtures\V1\*.mcm, .\MagickCrop.Tests\Fixtures\V1\*.png $suite
Set-Content -LiteralPath "$suite\corrupt.mcm" -Value 'not a zip'
Copy-Item "$suite\calibration-v1.mcm" "$suite\same-id-copy.mcm"
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release "-p:Platform=$platform"
dotnet publish .\MagickCrop\MagickCrop.csproj -c Release "-p:Platform=$platform" -r $rid --self-contained -o "$suite\candidate"
pwsh -NoProfile -File .\MagickCrop.Tests\Fixtures\V1\Measure-DesktopBaseline.ps1 -PrepareOnly -OutputDirectory "$suite\images"
$exe = "$suite\candidate\MagickCrop.exe"
$large = "$suite\images\large-baseline-24mp.jpg"
$storage = Join-Path $env:LOCALAPPDATA 'MagickCrop\Workspace'
$layout = Join-Path $storage 'layout-v1.xml'
$recovery = Join-Path $storage 'Recovery'
```

Stop if build/test fails or `$exe` or `$large` is missing. Keep an unmodified v1 build from `main` or the previously installed release for compatibility tests; **`--legacy-workspace` on the candidate is not a v1 compatibility test**. For launch steps below, `& $exe` opens the candidate, and `& $exe --legacy-workspace "$suite\calibration-v1.mcm"` opens its opt-out.

## 1. Data safety and recovery (V2-R-T1 and V2-04-T1)

| Case | Steps | Expected |
|---|---|---|
| 1.1 Bad project | With `calibration-v1.mcm` open, drag `corrupt.mcm` into the workspace. Repeat via File > Open. Repeat via Explorer when the candidate owns the `.mcm` association (4.1). Dismiss the error and edit the valid tab. | An error InfoBar identifies `corrupt.mcm` and is dismissible; no extra tab, crash, lost edit, or modal system error. |
| 1.2 Bad layout | Save pane layout and exit. Copy `$layout` to `$suite\layout-backup.xml`. In the disposable profile only, edit the layout envelope version to `2`; record its hash with `Get-FileHash $layout`. Launch, open a project, then exit. Repeat with the layout text replaced by `<MagickCropWorkspace`. After both checks, restore the backup with the app closed. | Default live panes, a visible warning, no documents recreated; the bad file's hash is unchanged after exit. |
| 1.3 Clean photo | Open `calibration-source.png`; Fit, pan/zoom, and resize the window. Wait 10 s and close the tab. Reopen, draw a distance, undo once and close again. Paste a bitmap from the clipboard and try closing that tab. | The original photo offers no save prompt on either clean close and writes no recovery. Paste offers to save. Cancel leaves it open; Discard closes it. |
| 1.4 Two-tab demo | Open `calibration-v1.mcm` and `calibration-source.png`. On the calibrated tab draw another distance, float **Measurements**, and click the floating pane. Switch tabs and back. Undo and redo, then Save As `round-trip.mcm`. Reopen it; save pane layout and restart. | Only the intended tab changes. New distance is in mm, original distances remain 30.00 and 25.00 mm. The measurement and scale survive reopen. Pane placement returns on restart; prior document tabs do not. |
| 1.5 Crash and restore | Open the large JPEG and `same-id-copy.mcm`, edit both, then wait until `Get-ChildItem -LiteralPath $recovery -Filter '*.mcm' -Recurse` lists both new recovery files. In Task Manager end **only the candidate process**. Relaunch; select **Not now** once, exit, then relaunch and **Choose** one document. Cancel a close, cancel the Save As picker, then save as `recovered.mcm` in `$suite`. Exit cleanly and restart; use **Restore all** for the other. | The startup prompt lists the unsaved runs, not normal recent files. Not now and both cancellations leave recovery on disk. Save needs a new path and removes only that tab's recovery copy. The other remains until restored and resolved. Neither input file changes. |
| 1.6 Confirmed discard | Repeat a crash with a disposable edit. At startup choose **Discard... > Keep** first. Relaunch and choose **Discard... > Discard**. Repeat once by restoring a document, then discarding it from the tab's close prompt. | Keep leaves files available. Confirmed discard removes only selected recovery data and stops offering it. Legacy entries in `%LOCALAPPDATA%\MagickCrop\Projects` are untouched. |
| 1.7 Save and Close during recovery | On the 24 MP image, Save As `large.mcm` once. Move a measurement and press Ctrl+S immediately, and again on a different edit around the next five-second recovery tick. Do the same with Ctrl+W and choose Save. Open the saved file in the actual v1 build. | Save/Close are not silently dropped or refused because recovery is writing. Latest measurement and units reopen in both versions. If the race is too fast to see, note that the in-flight ordering is covered by the deterministic test. |

For an actual failed save in 1.5 or 3.7, copy `calibration-v1.mcm` to `$suite\locked-target.mcm`. Hold it open with `$lock = [IO.File]::Open("$suite\locked-target.mcm", 'Open', 'Read', 'Read')`, then try Save As to that file and confirm replacement. The app should show an error and retain the tab and recovery. Run `$lock.Dispose()` before checking the target hash and retrying Save As.

## 2. Resource and timing comparison (V2-R-T2)

Compare Release builds of the candidate and **`eb662fe`**. Build that revision in a separate worktree so the candidate changes stay untouched:

```powershell
git worktree add --detach "$suite\before-src" eb662fe
dotnet publish "$suite\before-src\MagickCrop\MagickCrop.csproj" -c Release "-p:Platform=$platform" -r $rid --self-contained -o "$suite\before"
```

Use the same profile conditions, display scale, window size, fixture, and tool sequence. Run one build at a time. Save a video or take at least five stopwatch samples per latency case; report the median and any long stalls. Use `-PrepareOnly` above for the deterministic photo: the v1 cycle runner expects root-level JPEGs and the legacy welcome button, so do **not** run its v1 verification stages against the workspace.

To produce the heavy-project fixture with 2,000 markup strokes and 50 distances without drawing them by hand:

```powershell
$heavy = "$suite\heavy.mcm"
Copy-Item "$suite\calibration-v1.mcm" $heavy
$zip = [IO.Compression.ZipFile]::Open($heavy, [IO.Compression.ZipArchiveMode]::Update)
try {
    $entry = $zip.GetEntry('measurements.json')
    $reader = [IO.StreamReader]::new($entry.Open())
    try { $m = $reader.ReadToEnd() | ConvertFrom-Json -AsHashtable } finally { $reader.Dispose() }
    $stroke = $m.MarkupStrokes[0]
    $distance = $m.DistanceMeasurements[0]
    $m.MarkupStrokes = @(1..2000 | ForEach-Object { $stroke })
    $m.DistanceMeasurements = @(1..50 | ForEach-Object { $distance })
    $entry.Delete()
    $writer = [IO.StreamWriter]::new($zip.CreateEntry('measurements.json').Open())
    try { $writer.Write(($m | ConvertTo-Json -Depth 20 -Compress)) } finally { $writer.Dispose() }
} finally { $zip.Dispose() }
```

For each build, launch with its own empty temp directory. This makes post-close file counts attributable to that process. Set `$runExe` to `$exe` or `"$suite\before\MagickCrop.exe"` and give `$scratch` a **new** path on each run:

```powershell
$scratch = "$suite\temp-after"       # Use temp-before for eb662fe
New-Item -ItemType Directory -Path $scratch | Out-Null
$savedTmp, $savedTemp = $env:TMP, $env:TEMP
try {
    $env:TMP = $scratch
    $env:TEMP = $scratch
    $app = Start-Process -FilePath $runExe -PassThru
} finally {
    $env:TMP = $savedTmp
    $env:TEMP = $savedTemp
}
```

At each sample point, wait the same interval (e.g. five seconds after busy indicators disappear) and record:

```powershell
Get-Process -Id $app.Id | Select-Object Id, PrivateMemorySize64, WorkingSet64, HandleCount
Get-ChildItem -LiteralPath $scratch -File -Recurse -Force | Measure-Object Length -Sum
```

| Case | Steps and measures | Expected |
|---|---|---|
| 2.1 Undo and commits | On the 24 MP photo, draw a distance and time Ctrl+Z and Ctrl+Y to visible completion on both builds. Separately time Undo after a 90° rotate. On `heavy.mcm`, add one distance and time from release to the dirty tab update. For actual per-commit CPU/wall time, attach a profiler to the running process and sample `EditorSurface.FlushDocumentEdits`; label video timings **UI latency**, not CPU time. Pan/zoom, press and release modifiers, then Alt+Tab back without editing. | Geometry-only history is faster or no worse; image history still restores the original raster. No phantom undo step or dirty flag for navigation. Profile and record commit timings against the same input. |
| 2.2 Export estimates | Save a 24 MP project copy with both a measurement and markup; open the same archive on both builds. Use **File > Export**, choose PNG, turn off **Resize image**, and time the first estimate and repeated toggles returning to the same layer selection. Repeat for all four pairs; export each. | Repeating a pair is faster or no worse; dimensions and layer alignment match the baseline. Verify final file size against the last estimate, allowing display rounding. |
| 2.3 Temp lifetime | Repeat five cycles with the same process: open the large photo, rotate CW once, then close and discard. Sample before the first open and after each close. On the candidate with a smaller copy, make 105 rotations, undo until disabled, branch from an undone edit, then **Image > Reset to original...**. Repeat Reset on an edited `.mcm` and on pasted content after saving. | No steady growth in the candidate's closed-tab `MagickCrop-Editor-*` folders or loose working images. At most 100 undo steps, redo branch gone after a new edit, Reset still reads the original. Never delete or overwrite the input photo. |
| 2.4 Per-tab memory | Make 10 differently named copies of the 24 MP JPEG; the same path will activate an existing tab rather than add one. Record idle private bytes and working set at 0, 1, 5 and 10 tabs and again after Close All. Switch among first/last tabs and record visible latency. | Record the growth per tab and whether it returns near the initial working range; do not infer a leak from one peak. If growth is material, flag the measured trade-off for inactive bitmap/histogram/minimap eviction before setting V2-05B budgets. |

Record a table with **build, case, sample values, median or post-close trend, and delta**. Do not close V2-R-T2 on unmeasured or materially regressed results.

## 3. Workflow parity and workspace UX (V2-R-T3 and V2-04-T2)

| Case | Steps | Expected |
|---|---|---|
| 3.1 Shortcuts and focus | With canvas focus, use `H D A R C P T V`, Ctrl+0 and Ctrl+1. Make an edit; use Ctrl+Z, Ctrl+Shift+Z, and Ctrl+Y. Open Export with Ctrl+E, then cancel. Repeat single keys while typing in markup text, holding Shift/Alt, using a number box or combo box, and with a menu open. Try Space to pan in grid/edge mode and arrows to nudge a transform handle. | Keys select the advertised tools only in canvas context. Undo and both Redo chords target the selected document. Typing, menus, number/combobox keys, Space and arrows keep their normal behavior. |
| 3.2 Rail and options | Use both halves of each split tool button: choose a different tool with the arrow, switch to Pan, then click the glyph. Compare shapes vs markup and draw-edge vs markup line. Use Tab and the arrow keys to reach the rail and choose a tool without the mouse. At the 460-DIP minimum, use Distance, Angle, Polygon, Perspective, Crop, Tri-fold, Un-warp, Edge correction, Grid straighten and Object erase (if supported). Open the calibration dialog. | The glyph activates the group's last used tool; the arrow only exposes choices. Distinct tool icons, readable tooltips and focus, active state follows the tab. Hints appear without hover; long text trims without hiding Apply/Cancel or causing an extra row. Calibration states what to enter. |
| 3.2a Labelled tool list | With a new profile, confirm the rail starts as the labelled list. Click the toggle under the rail, then use **View > Show tool labels** to switch back and forth, with and without a document open. In the labelled list at the 480-DIP minimum height, scroll with the wheel, drag with one finger and fling past both ends. Press `T`, then `H`, and click a tool near the bottom. Tab to the toggle and press Space. Narrow the window below 633 DIP and widen it again. Restart the workspace, then finish by switching back to icons, which later cases expect. | Every tool shows its name and shortcut under its group heading. Touch scrolls the list without choosing a tool or moving the window. A shortcut scrolls its tool into view; nothing sits under the scroll bar. A narrow window shows icons and disables the toggle, whose tooltip says to widen the window; widening restores the list. Switching back to icons refits the rail. The view chosen last returns after restart. |
| 3.3 Modes and overlays | Follow the [baseline feature inventory](00-baseline.md) in both shells: transform, measure/construct, guide, image picker/threshold/local area, pen/highlighter/text/shape/eraser. Click unused canvas with each, then Escape. Draw and cancel a draft distance/polygon/text; complete other edits then undo/redo. Test invalid Edge/Grid Apply before placing points. | Rail/status agree with editor; Escape exits the tool (or cancels text editing first), does not discard completed geometry. No cross-layer input, unintended history entry, or unthemed validation interrupt. Edge/grid instructions appear as warnings. |
| 3.4 Pending operations and panes | With two disposable tabs, leave a perspective transform pending on A. Float Navigator or Measurements, focus it, switch to B, use a slow adjustment on the large image, then switch to A and **View > Reset workspace**. Try closing B during its foreground operation. Return to A and apply its transform. | Pending controls, overlays, selections and calibration stay with their tabs. Busy close is refused, then works after the operation. Reset changes pane placement only; no lost A handles or B edit. Float/dock/auto-hide, restart without stale docs, and repeat docking with one monitor disconnected if available. |
| 3.5 Export parity | In `calibration-v1.mcm`, export the four layer combinations to PNG with resizing off at Fit and zoomed, with Measurements floating and focused. On a different photo, export while a perspective transform is pending, then apply it and export again. Check the sparse `legacy-defaults.mcm` separately. | Calibrated outputs are 640 x 360 and each enabled layer aligns to the [fixture landmarks](00-baseline.md#v1-compatibility-fixtures). Pending export is uncorrected; applied export reflects correction. Sparse fixture reads 80.00 pixels. |
| 3.6 Recents and progress | Open two disposable files with the same base name in different folders and save a third project. Open the large JPEG with an existing tab selected. Close all clean tabs; inspect both welcome and File > Recent. Remove an entry via the welcome button and another via the menu's right-click action. Reopen one removed file from its original path. | Visible `Opening <name>...` progress even with another tab active. Recents use real filename, folder and thumbnail, newest first; reopening a path does not duplicate it. Removing only changes the list. Reopening restores the entry. |
| 3.7 Close All vs exit | Create three dirty tabs. Ctrl+Shift+W, then choose Discard for the first and Cancel for the second. Recreate three dirty tabs and repeat the same choices using the window close button. Try a canceled Save As or simulated failure when a close asks to save. | Close All removes only the first tab. Exit Cancel keeps all tabs. Failed/canceled save keeps the affected tab and its recovery; a busy editor is never disposed. |
| 3.8 Alpha and JPEG compatibility | Open a transparent PNG with a sharp opaque shape. Export PNG with no layers and no resizing, rotate CW four times, and export again. Compare decoded pixels (not the encoded filenames or file hashes) in an image diff tool. Save as `.mcm`; inspect a copy as ZIP, then reopen it in both shells and the v1 build. | While editing, PNG retains transparency and after four rotations pixels match. `.mcm` contains `metadata.json`, `measurements.json`, genuine JPEG `image.jpg`, and an opaque image when reopened. Legacy opt-out image handling is unchanged. |
| 3.9 Pen drawing and pane splitters | With a pen, draw markup strokes toward and across the canvas edge near the pane divider. Start on the divider and resize with the pen, then with the mouse. Try both the divider beside the canvas and one between stacked panes; repeat with touch if available. | Canvas strokes that begin on the image do not resize panes. Divider drags show an in-window preview and apply on release. No `ObjectDisposedException` for `HwndSource` appears in the log. |
| 3.10 Touch navigation while drawing | With Markup Pen selected, draw with a pen, drag the image with one finger, then pinch with two fingers. Lift your fingers and draw again without switching tools. Repeat with Highlighter, Eraser and Freehand Length; also try a mouse stroke. | Fingers move or zoom the canvas without leaving strokes, erasing ink, or adding undo entries. The selected tool stays active and still responds to pen and mouse. |

## 4. Published and installed activation (V2-05C)

Test each applicable row on **published ARM64**, **published x64**, and the **installed MSIX**. Use **Not run: no association / no package / no hardware** when a required environment is absent, not Pass. Use only a disposable account to change Explorer associations.

| Case | Steps | Expected |
|---|---|---|
| 4.1 Explorer cold and warm | With no workspace process, double-click `calibration-v1.mcm`. Minimize the workspace and double-click `same-id-copy.mcm`, then repeat with the first file. Open the corrupt copy. | Cold launch opens the first tab. Warm activation restores/brings forward the existing window, adds one independent copy, then reselects the first tab without duplication. Corrupt input shows an error without a second workspace. |
| 4.2 All arguments | With no app running execute `& $exe "$suite\calibration-v1.mcm" "$suite\legacy-defaults.mcm" "$suite\calibration-source.png"`; repeat while the workspace is running. | All three files open; warm repeats reuse the same tabs. |
| 4.3 Photos Share | In Photos, share `calibration-source.png` to the installed app cold, then share a different file while the workspace is minimized. If a sender exposes a bitmap-only Share payload, repeat with it. If Camera is offered and hardware is available, cancel once and capture once. | Cold and warm shares both open; the warm one uses the existing workspace. Share ends with success or a reported error, not a stuck panel. A bitmap-only share behaves like an unsaved import and can Reset to Original. Camera cancel opens no tab. |
| 4.4 Opt-out and upgrade | With a v2 workspace running, launch the candidate using `--legacy-workspace` and one `.mcm` path. Repeat with `MAGICKCROP_WORKSPACE_PREVIEW=0`; in that environment, also try `--workspace-preview`. On the installed path, upgrade a disposable v1 profile containing a project and legacy recovery/recent data. | Opt-out opens its own legacy window and does not forward. Explicit preview overrides the environment setting, but not `--legacy-workspace`. Upgrade preserves legacy data, and workspace recovery does not erase it. |

## 5. Light, Dark and High Contrast (V2-R22)

For each Windows theme, exit and start the workspace again. In Light, record startup video or watch the initial frame for any dark flash. Switch themes once with the workspace open to verify it updates without losing tabs. Use Snipping Tool and save a labeled screenshot for each of the following in each theme:

- Welcome with recent thumbnails and the remove button; File menu and a rail flyout with keyboard focus.
- The labelled tool list with an active tool, a disabled tool and the scroll bar, before and after opening a document.
- Options strip in Construction, Image, Markup, and each transform context, at normal and minimum width.
- Measurements, Navigator and Histogram docked, then floating; include a threshold marker, handle and selection on a contrasting image.
- Open calibration, Save Options and aspect-ratio dialogs; also capture an error InfoBar.

**Expected:** Contrast theme respects system colors and focus cues, Light starts light, controls and annotations remain legible on representative backgrounds, and no title, field, or buttons are clipped or lost. The legacy opt-out still starts dark.

Keep the artifacts under `$suite`; report results as `case | build | pass/fail/not run | actual | artifact`. Record the approved close, activation, and archive behavior as intentional differences in the [progress log](review-fixes.md#progress-log). Keep fixture copies and any failed-state evidence until the corresponding failures are resolved.
