# 00 - Baseline and inventory

[Roadmap](README.md) | [Workspace design](workspace-design.md) | [Next: docking spike](01-docking-spike.md)

**Prerequisites:** None. This milestone and the docking spike can run independently.

**Scope:** Establish what v2 needs to preserve and how to verify it. Do not change production behavior.

## Implementation checklist

- [x] **V2-00A - Inventory the current workspace.** See the [feature inventory](feature-inventory.md) for entry points, enablement, tool-state side effects, and proposed v2 destinations or retirements. It covers the four sidebar tabs, canvas toolbar/context menu, welcome screen, dialogs, and keyboard ownership. The source trace includes tab-dependent tool deactivation and input, Construction across Measure and Transform, and separate V2-04B release decisions for Camera and Overlay Mode.
- [x] **V2-00B - Establish document and file fixtures.** The [fixture set](#v1-compatibility-fixtures) covers a calibrated non-uniform resize, a sparse legacy package, construction, markup, and both ink layers. The package tests check the archived images, saved coordinates and values, legacy defaults, and save/reopen compatibility.
- [ ] **V2-00C - Record behavior and performance baselines.** Characterize zoom/pan/pinch, fit and actual size, pixel precision and arrow-key nudge, tool entry/exit, undo/redo, and save/export (including when a pending transform is applied). Capture reference exports with no overlays, with each annotation layer separately, and with both; record options and alignment. Cover open dialog, recents, paste, drop, sample image, Explorer `.mcm` activation, and packaged Share; capture Camera and Overlay Mode behavior for their release decisions. Record repeatable startup, large-image open/edit, and open/close resource measurements; define budgets against those observations before tuning.

### Evidence to capture

| Area | Representative checks |
|---|---|
| **Transform and navigation** | Manual and detected perspective corners, aspect ratio, crop/resize, rotate/flip, tri-fold, unwarp, edge/grid corrections, minimap, precision loupe, and behavior on zoom/resize |
| **Image** | Local and full-image adjustment, lens correction, point/region pickers, histogram, and behavior when a geometric adjustment would invalidate measurements |
| **Measure and Construction** | Distance, angle, rectangle, polygon, circle, horizontal/vertical guides, freehand length, calibration, construction points/lines/faces, selection/visibility, and project round-trip |
| **Markup** | Pen/highlighter, shapes, text editing, grouping/move/resize/delete, clipboard behavior, and undo/redo |
| **File and recovery** | Explicit `.mcm` save versus image export, recents and autosave recovery, share and destination-folder actions, and failed/canceled open or save |

Use the existing project and MSTest paths for the baseline, on Windows with the SDK from `global.json`:

```powershell
dotnet build .\MagickCrop\MagickCrop.csproj
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=x64
```

Use `-p:Platform=ARM64` for the native build and tests on Windows ARM64. Check the current [PR CI workflow](../../.github/workflows/pr-ci.yml) if selectors or environments have changed. Record the commit, machine/architecture, fixture, and test procedure so later sessions can repeat comparable checks. Do not use manual observations as substitutes for automated tests where a stable model-level assertion is possible.

### V1 compatibility fixtures

The [fixture directory](../../MagickCrop.Tests/Fixtures/V1) contains synthetic grid art and hand-authored v1 JSON, built independently of the app's package writer. The sparse case omits the layout fields introduced in `847ab1c` and the stroke color introduced in `e3e473e`; it is not an archive recovered from a historical installation. No external images or personal project data are used.

| Fixture | Expected image and package state |
|---|---|
| [`calibration-source.png`](../../MagickCrop.Tests/Fixtures/V1/calibration-source.png) | Original 320 x 240 pixel grid with steel-blue landmarks. Use it for normal image-open and resize comparisons. |
| [`calibration-resized.png`](../../MagickCrop.Tests/Fixtures/V1/calibration-resized.png) | 640 x 360 pixels: nearest-neighbor enlargement by 2x horizontally and 1.5x vertically. This is the exact packaged raster, without annotations, before the v1 shell transcodes an opened image. |
| [`calibration-v1.mcm`](../../MagickCrop.Tests/Fixtures/V1/calibration-v1.mcm) | Format 1; original size 320 x 240, saved `ImageGrid` 497 x 257 DIPs (480 x 240 image area plus a 17-DIP stock resize grip in each dimension), `Stretch.Fill`. The encoded bitmap is 640 x 360, not the saved grid size. `image.jpg` contains the bytes of `calibration-resized.png`, not JPEG. |
| [`legacy-defaults.mcm`](../../MagickCrop.Tests/Fixtures/V1/legacy-defaults.mcm) | Actual 320 x 240 JPEG in `image.jpg`. No saved sizes, stretch, project ID, global calibration, stroke color, or newer overlay lists. Expect normal fit with `Stretch.Uniform`, default blue, and a single `(40,40)` to `(120,40)` distance reading `80.00 pixels`. |

Both archives contain exactly `metadata.json`, `measurements.json`, and `image.jpg` at the root. The package loader must preserve the encoded raster bytes; the legacy UI's subsequent JPEG transcode is separate. Compare UI exports to the V2-00C captures rather than requiring byte equality with the source PNG.

Use the following expectations for `calibration-v1.mcm`. Positions are saved canvas coordinates, independent of pan and zoom. Calibration is 0.25 mm per canvas unit.

| Layer | Expected position and value |
|---|---|
| Distances | `(60,40)` to `(180,40)` = 30.00 mm; `(300,40)` to `(360,120)` = 25.00 mm. At the fixture's 480 x 240 image-area basis these map to the raster landmarks `(80,60)` to `(240,60)` and `(400,60)` to `(480,180)`. |
| Rectangle measurement | `(60,80)` to `(150,120)` = 22.50 x 10.00 mm; area 225.00 mm². |
| Construction | Points `(210,110)`, `(270,110)`, `(210,190)` with three connected lines form one triangular face. Perimeter 60.00 mm, area 150.00 mm²; the horizontal line readout is 15.00 mm. |
| Measurement ink | Purple stroke through `(60,170)`, `(90,210)`, `(120,210)`; saved length 80 canvas units / 20.00 mm; label at `(126,207)`. |
| Markup | Orange rectangle `(330,148)` to `(435,201)` and `Markup V1` text at `(330,126)`; yellow highlighter through `(331,185)`, `(378,173)`, `(432,184)`. |

For V2-00C, open `calibration-v1.mcm` and export PNG at native resolution with **Resize** off. All four outputs should be 640 x 360: neither group (grid only), measurements only (measurements, construction and purple ink), markup only (orange text/rectangle and yellow ink), and both. Compare the included overlay positions against the same steel-blue landmarks at Fit and at a second zoom. Capture the actual desktop exports and settings in V2-00C; the reference raster here is not an annotated UI export.

Regenerate on Windows with PowerShell 7 or run the fixture tests from the repository root:

```powershell
pwsh -NoProfile -File .\MagickCrop.Tests\Fixtures\V1\New-V1Fixtures.ps1
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release --filter FullyQualifiedName~V1PackageFixtureTests
```

Pass `-OutputDirectory` to the generator to compare a separate copy. The four outputs regenerated byte-for-byte on Windows 11 ARM64 (build 26300, PowerShell 7.6.10); codec versions on other systems may affect encoded bytes. All 37 repository tests, including the three fixture tests, passed on .NET SDK 10.0.404 from the `v2` working tree based on `6a49e62`.

### V2-00C desktop capture

**Reported pass, 2026-11-27:** The user confirmed the calibrated fixture at Fit and a second zoom; the four 640 x 360 PNG layer combinations with **Resize image** off; save/reopen of a `.mcm` copy; and the sparse legacy fixture's 80.00 pixels readout. The report did not include display scale, build identity or the exported files. Retain `plain.png`, `measurements.png`, `markup.png`, and `both.png` for later comparison. Do not overwrite the original fixtures.

The following checks are still unrecorded. Use the same regular app build, disposable files, and Windows display scale for each pass. Record observed behavior (including any differences) or the reason a check is unavailable. Use a disposable Windows user profile when testing recents/recovery so existing user projects are not affected.

| Check | Reproduction and comparison |
|---|---|
| Viewport and precision | With `calibration-v1.mcm`, middle-drag to pan, pinch on a supported touch device, then use toolbar **Reset** (legacy 100% viewport scale, not a 1:1 bitmap command) and **Fit image**. On a fresh `calibration-source.png`, open **Transform Image**, drag a corner to reveal the precision loupe, and release. Press Right, Shift+Right, Ctrl+Right with the corner safely away from bounds; expected increments are 1, 10 and 0.25 canvas units. Repeat with a text field or slider focused; the corner should not move. |
| Tool state and history | On the calibrated project, try selecting or dragging a Construction point on **Measure**, **Transform**, then **Markup**. Verify the first two are interactive and the third is not. Draw a pen stroke and leave Markup; the tool deactivates but the stroke stays. Open an unfinished polygon on Measure and press Escape; check the gesture is canceled and pan works again. Try undo/redo for a completed markup or resize edit, including Ctrl+Z while a text editor has focus. On a disposable copy, confirm what Measure's **Clear all** removes from both layers and whether Undo restores it. |
| Pending versus applied transform | Open `calibration-source.png`, choose **Transform Image**, select an output aspect ratio different from 4:3, and move a corner. Export `perspective-pending.png` with resize and both overlay options off, then explicitly **Apply Transform** and export `perspective-applied.png` the same way. The pending export should still be the uncorrected 320 x 240 image; check the applied export uses the corrected geometry. Record the aspect ratio and output dimensions. |
| File entry and recovery | Cancel the Open and Save dialogs, then open the source image, close it with the sidebar X, and reopen it from **Recent Projects**. Compare paste (image on clipboard, app at welcome) and Explorer drag/drop (photo first, then `.mcm` separately). Try opening an Explorer-associated `.mcm` with the app closed and already open. Record where each opens and whether state is preserved. No in-app sample command was found; opening the fixture is not a test of that entry point. |
| Packaged paths | In a packaged build, send a disposable image to the app from Windows Share with the app closed and already open. If a camera is present, exercise Camera cancel and capture. Record package/build and hardware or mark the paths unavailable on this machine. Overlay Mode is wired but collapsed in v1; record it as unexposed unless a shipped entry path is found. Both feature decisions stay with [V2-04B](04-workspace.md#implementation-checklist). |

#### Performance baseline

Close other app instances. Use a Release build and the same machine, profile, declared Windows display scale, and build type when comparing to v2. Use a disposable Windows user profile: the launcher isolates the app's temp files but the app still writes its normal recents/recovery data in the current profile. Run from the repository root in an interactive PowerShell 7 terminal:

```powershell
$rid = 'win-' + [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
dotnet publish .\MagickCrop\MagickCrop.csproj -c Release -r $rid --self-contained -o ".\bld\V1Baseline\$rid"
pwsh -NoProfile -File .\MagickCrop.Tests\Fixtures\V1\Measure-DesktopBaseline.ps1 `
    -Executable ".\bld\V1Baseline\$rid\MagickCrop.exe" -OutputDirectory .\bld\V1Baseline\capture-01
```

The script generates a deterministic 6000 x 4000 JPEG, starts five fresh processes, and measures launch to an input-idle, responding main window. It closes the first four windows itself; the final process is used for the cycles. OS cache state is not controlled; report the first startup separately and the median of the remaining launches. `-PrepareOnly` generates the same input and its manifest in a new output directory without launching the app.

**Startup evidence, 2026-11-27:** v1 `1.14.0.0` from the self-contained `win-arm64` build, Windows 11 build 26300, 150% display scale. `bld\V1Baseline\capture-01\samples.csv` has all five startup readings: 1,546 ms first; 892, 940, 901, and 906 ms thereafter (903.5 ms median). The last window exited before the cycle samples. Preserve those results and the original CSV schema.

**Incomplete cycle attempt:** Preserve `bld\V1Baseline\capture-02` separately. Its executable and fixture SHA-256 values and OS match `capture-01`, but the declared display scale is 200%, not 150%. The CSV has only `before-cycles` and a cycle 1 row labeled `open`, with zero temp files in both. The CSV's last write was about 64 minutes after the manifest's capture timestamp; that interval is not an open duration. There is no verified open, edit, close, or action timing in this folder. Do not use it as performance evidence.

For the remaining cycles, set the actual display scale to 150% to match the startup capture and reuse the published executable if its SHA-256 still matches. Use a new results directory:

```powershell
pwsh -NoProfile -File .\MagickCrop.Tests\Fixtures\V1\Measure-DesktopBaseline.ps1 `
    -CyclesOnly -Executable .\bld\V1Baseline\win-arm64\MagickCrop.exe `
    -OutputDirectory .\bld\V1Baseline\capture-03
```

1. Declare the actual display scale and choose `VIDEO` (recommended) or `STOPWATCH`. Keep the app window restored and accessible while using the terminal. Start recording on the welcome screen or prepare the stopwatch, then type `READY`. Keep the same app process alive through all five cycles.
2. At `OPEN`, use **Open Image...** with the exact generated fixture path printed by the script. Time from accepting the file dialog to the landscape image being rendered, the busy indicator clearing, and controls being enabled. Leave the Transform tab and its rotate command visible before confirming `OPEN`; switching tabs is not part of the timing.
3. At `EDIT`, click **Rotate 90° CW** once. Time from the click to the portrait image being rendered, the busy indicator clearing, and controls being enabled. Confirm `EDIT`.
4. At `CLOSE`, use the **sidebar file X**, not the window X. Confirm `CLOSE` only after the image is gone and the welcome screen has returned. Repeat the three actions for each cycle. Type `ABORT` if an action or timing was missed; don't repeat the action in the same stage or enter an estimate. Use a fresh directory for a rerun.
5. With a stopwatch, enter the measured whole milliseconds when prompted after each open or edit. With video, stop recording after the last close and enter the action durations in the same terminal when prompted. Use elapsed video timestamps (for constant frame rate, round `1000 × elapsed frames / frames per second` to whole milliseconds); retain the recording with the capture when available. Do not include file-picker browsing, switching to the terminal, or time between prompts.

The script checks that the original window still responds. After open and edit, it also checks the enabled Rotate command via Windows UI Automation and requires exactly one new nonempty working image directly in the process's dedicated temp directory. V1 transcodes the open into a new JPEG there and writes a new image for the rotation; nested autosave staging files count toward resource totals if present but cannot satisfy this check. The probe checks 6000 x 4000 → 4000 x 6000 and three asymmetric color landmarks to distinguish CW from CCW while allowing JPEG color variance. The sidebar close resets the welcome screen and clears history but does not unlink the working files, so the script verifies the enabled welcome **Open Image...** button through UI Automation, not an empty temp directory. The precise click, visual rendering/busy transitions, and transcribed timing are still operator-attested; UI Automation and file checks do not time the UI or prove every visible pixel. An unavailable UI Automation check fails the stage instead of falling back to confirmation alone.

`samples.csv` retains the startup columns and adds `ActionMs` and `WorkingImage` for open and edit. Resource counters are checkpoints sampled after confirmation and a two-second settle, not peaks. Video transcription fills in `ActionMs` after all resource checkpoints; blank timings, missing stages, and rejected stages are not budget evidence. Only a run with all configured stages and measured timings gets a `Complete` cycle capture and `PerformanceReference` in `environment.json`. The summary gives the first launch and warm-startup median if collected in that run, open/edit medians, provisional ceilings of the median plus the larger of 20% or 100 ms, and last-minus-first close changes for private bytes, working set, handles, temp files, and temp bytes. `-CyclesOnly` does not import startup readings from another capture.

Before adopting any budget, review the actual measurements and the close-cycle trend (not just the delta); require no sustained post-close growth beyond the v1 trend. Use all five cycles for sign-off, confirm the provisional ceilings on the release comparison machine before tuning, and only compare captures with the same declared display scale. The revised desktop capture is unrun; there is no approved open/edit or resource budget yet.

**Automated check, 2026-11-28:** On Windows 11 ARM64 (build 26300), .NET SDK 10.0.404 built the app with `dotnet build .\MagickCrop\MagickCrop.csproj -p:Platform=ARM64`; `dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=ARM64` passed all 37 tests. PowerShell 7.6.10 regenerated the byte-identical 24 MP fixture with `-PrepareOnly` and rejected an existing output directory without changing it. Off-desktop helper checks accepted the expected open/CW images, rejected wrong and nested images, and verified the medians, ceilings, close deltas, and incomplete-capture rejection. The app was not launched for these checks; the live UI Automation checks are still unverified.

## Test to know

- [ ] **V2-00-T1 - Can we reproduce the baseline?** After V2-00C, run the build and tests above and distinguish existing failures from new regressions. Reopen the non-uniformly resized v1 fixture, check its calibration and overlay placement at two zoom levels, and reproduce the reference exports. Verify the inventory lists Camera and Overlay Mode and names where their release decision is recorded. Stop before milestone 02 until another session has enough evidence to repeat these comparisons.

## Exit gate

V2-00-T1 passes. Every current behavior has a proposed v2 destination, a recorded retirement decision, or a named milestone that owns the unresolved decision. There is a repeatable comparison for save/load, editing precision, and performance. Existing failures are identified before a behavior-preserving extraction begins.

**Handoff:** V2-00A traced the shipped and hidden entry points at `355005634a5f78e263b0d59dc321b4f986d47d8c`; see the [feature inventory](feature-inventory.md). V2-00B added the fixtures; the user passed the desktop compatibility checks listed above. For V2-00C, preserve `capture-01` (five startup readings) and `capture-02` (unverified partial). Next: validate the revised `-CyclesOnly` workflow on the desktop with the existing self-contained `win-arm64` build, then finish the unrecorded desktop matrix and review the performance evidence. V2-00C and V2-00-T1 remain open; complete them before editor extraction.
