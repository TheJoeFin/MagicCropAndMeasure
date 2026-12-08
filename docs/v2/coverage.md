# Whole-app coverage plan

[Feature inventory](feature-inventory.md) | [Desktop test plan](review-fixes-test-plan.md) | [Automation commands](../../UiTests/README.md)

**Goal:** Account for every shipped workflow, including the legacy opt-out while it ships.
Use deterministic tests for application-owned logic and desktop tests for real input,
rendering, focus and dialogs. Verify packaged, hardware and display paths in their target
environments. Track managed line and branch coverage separately; neither measures how
many workflows work. A menu being present or a tool entering its mode is not evidence that
the tool works. Close a row only when meaningful outcomes and the relevant failure or
cancel paths have evidence.

## Plan and progress

| Area | Automated evidence so far | What remains for high confidence |
|---|---|---|
| Documents and history | Path deduplication, per-tab history, lossless editing, Save As conflicts, failed replacement, close/cancel and clean opens. Pixel checks through PNG, JPEG, BMP, TIFF and WebP import. Historical desktop picker, recents and close smoke cases. | Multi-tab sequences during real pending edits, canceled/failed saves through the picker, drag/drop, clipboard import and remaining input variants. |
| Recovery and compatibility | Orphan detection and owner locking, failed-save retention, v1 fixture round-trips, historical desktop crash/Restore All/save. A desktop case scripts deferral, selective restore of two copies, and canceled/confirmed discard. | Verify the new desktop case and Restore All with multiple documents. Open a v2 save in the actual v1 app and verify an installed v1-to-v2 upgrade. |
| Crop, resize and perspective | Component checks for crop pixels and cancel/undo/redo, all four resize layer choices and archive reopen. Perspective checks cover immediate Apply after detection, calibration, and rejection of crossed handles. The [photo-to-page scenario](workflow-review.md) checks the automatic outline, default crop, Enter, corrected size and fitted view; reopening keeps adjusted corners, and an undetected wide image starts its corners inside the image. Gesture checks drag corners off-centre through Apply to pixels, clamp to the image and honour the outside toggle, nudge with each arrow-key step, and drag the resize grip through Apply. Desktop crop and resize cases are scripted. | Run desktop cases; cover real handle hit testing and capture, the aspect-ratio dialog, skewed inputs and export after Apply. |
| Other transforms | Raster checks for tri-fold, un-warp, edge correction, grid straighten, detection ranking, flips and quarter turns. Component checks for tri-fold Cancel/Apply/Undo, both un-warp modes, and missing-geometry correction warnings. Gesture checks drag every tri-fold and un-warp handle through Apply to pixels. They check that the outline and curves pass through the dragged handles, that fold and midpoint handles clamp, nudge and follow the outside toggle, that a mode switch mid-drag drops the handle, and that neighbour-jump buttons follow each mode's ring. Precise rotation preview reset/cancel, alpha and undo/redo are tested in components and scripted on desktop. | Run the desktop rotation case. Exercise free rotation, real handle hit testing, successful grid/edge application from the canvas, and irregular/small inputs. |
| Image adjustments | Pixel and undo checks for thresholding, contrast, levels, gamma, grayscale, white balance, blur, despeckle, edge detection and local/full invert. Histogram refresh, typed EXIF/orientation and full-resolution lens correction are tested. | Point pickers and local adjustments at viewport boundaries, lens profile matching and persistence, lens dialog preview/cancel and measurement alignment, and Object Erase on supported hardware. |
| Measurement and construction | Distance/calibration desktop round-trip (historical), v1 overlay fixture, calibrated shape readouts and DTOs, guide geometry, construction face union, point/line/circle dependencies, drag transactions and boundary probes. Gesture checks place distance, angle, rectangle, circle and polygon measurements, apply the drag threshold, undo a point drag as one edit, cancel on lost or refused capture and on a mid-drag tool switch, and turn four constructed edges into the perspective quad. Desktop cases for placements, freehand and point chains are scripted. | Run desktop cases; cover point drags on shapes other than distance, handle remove/copy, general calibration changes, intersections and face selection on the canvas, and layer isolation across all tools. |
| Markup | Component text drafts, mixed selection/delete/undo, shape geometry, legacy group-move/clear history, whiteboard cleanup/gap repair, multicolor and edge-debris conversion, local source-ink removal, and converted ink save/reopen/undo. A gesture check draws a markup rectangle that becomes one undoable edit only after release. Historical desktop text/shortcut check; pen/highlighter/eraser/arrow case scripted. | Run the desktop case; cover mixed-group drags/resize, handles, layer visibility, dialog review interactions and additional photographed-board variants. |
| Export and appearance | Four export layer combinations in components; linked/unlinked size, quality, format and stale estimate handling. Historical desktop PNG dimensions and overlay pixels, welcome and minimum-width contrast. Native cancellation and JPEG are scripted. Settings round-trip and corrupt-file recovery are tested. | Verify desktop cancellation/JPEG and test other encoders, alpha and overlay alignment under resize, keyboard and screen reader access, all themes and DPI transitions. |
| Docking and performance | Component pane rendering, corrupt-layout fallback, history cap and scratch lifetime. | Real floating/auto-hidden pane focus, display disconnection, repeated large-image operations, memory/storage trends and latency budgets. |
| Legacy and Windows integration | Legacy startup selection and same-user/session forwarding tested in process. Historical unpackaged warm activation; legacy desktop `.mcm` open/canvas/close smoke scripted. | Run the legacy case and exercise its edit/save/reopen flow; verify published x64/ARM64, installed MSIX/Explorer/Photos Share, camera, touch/stylus and GPU/AI capability variations. |

## Verification gates

1. For each row, add the lowest-level test that can assert the result (pixels, geometry,
   history, archive bytes or a visible error). Add a real input flow when the result depends
   on WPF routing, focus, layout, or a Windows dialog. Use generated images and disposable
   profiles; don't change the user's clipboard, theme, associations, or projects.
2. Measure the ARM64/x64 component suite with `dotnet test` and the built-in
   `--collect "Code Coverage;Format=Cobertura"` collector. Compare unique instrumented C#
   lines tracked under `MagickCrop`, excluding generated sources, tests, and dependencies.
   Record the build and denominator; investigate material uncovered branches by behavior,
   not by writing tests for framework boilerplate.
3. Run desktop automation on an unlocked test desktop against the candidate build. Record
   build/hash, platform, DPI, theme and per-case outcomes. Complete the manual or installed
   checks that automation cannot represent. Keep the desktop and package results separate
   from MSTest and do not infer a pass from an unverified environment.
4. Review the remaining cases. For anything that cannot reach the target, document the
   reason and decide whether to extract a testable seam, use a dedicated Windows runner
   or hardware matrix, or accept an explicit manual check. Do not silently exclude it.

## Next coverage milestones

1. **Verify actual input.** Run all eight suites on an unlocked test desktop and keep
   the results and screenshots with the assembly hash. Fix failures before expanding
   the suites. Then prioritize real transform handles, point pickers, grouped markup
   gestures and clipboard/drag-and-drop on a disposable desktop. Do not drive the user's
   active desktop from CI. The [interactive runner](interactive-runner.md) describes the
   Windows Sandbox and dedicated-runner setups, and what to confirm in the guest first.
2. **Cover editor decisions without synthetic pointer events.** `EditorSurface.xaml.cs`
   still accounts for 2,299 of the 5,959 missed lines (down from 2,819 of 6,955), and the
   construction controller and overlay for another 468. The canvas pointer
   handlers now forward a `CanvasPointerEvent` carrying positions, button and modifier
   state. Mouse capture goes through a replaceable `PointerCapture` delegate, and the
   coordinate rules live in `CanvasGestureMath`. Gesture tests use this seam for transform
   handles (including tri-fold folds and un-warp midpoints), pan, zoom, the resize grip,
   measurement placement, markup shape creation and construction-to-transform. Next, apply
   it to edge-correction and grid markers, markup marquee and group moves, free rotation,
   and construction point drags and boundary probes. Keep real WPF routing and drawing
   checks on the desktop.
3. **Verify OS and display paths separately.** Use disposable, interactive Windows
   runners for x64/ARM64, theme/DPI, installed MSIX upgrades, `.mcm` association and
   Share activation. Use a hardware checklist for touch/stylus, camera and supported
   Object Erase. Add a repeatable large-image soak with memory, scratch and latency
   budgets instead of increasing line coverage with timing-sensitive assertions.

## Repeat the measurement

On native ARM64 Windows (use `x64` on native x64 Windows):

```powershell
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=ARM64 `
    --collect "Code Coverage;Format=Cobertura" --results-directory .\bld\coverage
```

Run this from the checkout root with the exact report from the test output. Both
absolute and checkout-relative `filename` values are matched against the Git index, so
new source files count only once they are staged (`git add -N` is enough).
The same line can be attributed to multiple classes, so count it once and treat any
positive hit as covered.

```powershell
$report = Read-Host 'Cobertura XML path'
[xml]$xml = Get-Content -LiteralPath $report -Raw
$root = $PWD.ProviderPath
$tracked = @{}
git ls-files 'MagickCrop/*.cs' | ForEach-Object {
    $tracked[[IO.Path]::GetFullPath($_, $root)] = $_
}
$lines = @{}
foreach ($class in $xml.SelectNodes('/coverage/packages/package[@name="MagickCrop"]/classes/class')) {
    $file = $tracked[[IO.Path]::GetFullPath($class.filename, $root)]
    if (!$file) { continue }
    foreach ($line in $class.SelectNodes('lines/line')) {
        $key = "${file}:$($line.number)"
        $lines[$key] = $lines[$key] -or ([int]$line.hits -gt 0)
    }
}
if (!$lines.Count) { throw 'Report does not match app sources in this checkout.' }
$hit = @($lines.Values | Where-Object { $_ }).Count
'{0:N0}/{1:N0} ({2:P2})' -f $hit, $lines.Count, ($hit / $lines.Count)
```

The root and package line rates include other assemblies or generated sources. Do not
compare them with this metric. Use branch reports to locate untested decisions; do not
treat a generated-inclusive collector branch rate as tracked-source branch coverage.

## Evidence log

| Date and build | Result |
|---|---|
| 2026-11-29, `6ca4546`, Windows 11 ARM64 | 94/94 Release MSTest cases; 6,213 of 15,809 instrumented app source lines (39.3%). |
| 2026-11-29, prior unpackaged ARM64 build | 7/7 desktop cases on Dark at 150% scaling. The recorded assembly hash differs from the baseline rebuild; this is historical evidence, not a current-build pass. |
| 2026-11-29, expanded worktree based on `6ca4546`, Windows 11 ARM64 | **164/164** Release MSTest cases on native ARM64 and **164/164** on emulated x64. Native ARM64 tracked app coverage: **8,853/15,808 (56.00%)**, up 16.7 percentage points. |
| Same worktree, desktop | **16 cases across 8 suites** parse and register with `-List`; none ran against this build. The current-build desktop, installed and hardware gates are still open. |
| 2026-11-29, same worktree plus the canvas gesture seam, Windows 11 ARM64 | **198/198** Release MSTest cases on native ARM64 and **198/198** on emulated x64, including 34 new gesture and gesture-math cases. Native ARM64 tracked app coverage: **9,870/15,859 (62.24%)**. This counts the three new seam files, which are not yet in the Git index; the index-only script reports 9,802/15,780 (62.12%). A mutation that ignored the handle grab offset failed the perspective drag test. |
| Same build, desktop | No desktop, installed or hardware case ran. Windows Sandbox is not enabled on the development machine; see the [interactive runner](interactive-runner.md). These gates are still open. |
| 2026-11-29, same app build plus tri-fold and un-warp gesture tests | **204/204** on native ARM64 and **204/204** on emulated x64. The app assembly hashes are unchanged; only tests were added. Tracked coverage, counting the seam files: **9,900/15,859 (62.43%)**. The gain is small because the existing apply tests already ran most of this code; the new cases add checks on outline and curve geometry, clamping, nudges, mode switching and jump buttons. Removing the outline and curve refresh from the drag path failed three of them. No desktop case ran. |
| 2026-11-29, same app build (`A1B5…158B`), unpackaged ARM64, developer desktop | **1/1** `Appearance` case passed (`welcome-and-minimum-width`, 15 s) on Dark at 192 DPI (200%), WinApp CLI 0.8.0. The other 15 desktop cases have not run against this build. |
| Same build and desktop, all suites | **11/16** desktop cases passed. The 5 failures need four kinds of fix. **App bugs:** construction readout placed with a stale size covers the area right of the first point and swallows the next Line-tool click (reproduced by `ConstructionReadoutIsCentredAboveItsFirstPoint`, which fails); the 78-DIP rotation box leaves about 21 DIP beside its spin buttons, so the value is invisible and a centre click hits the increment button. **WPF-UI behaviour:** a disabled `ContentDialog` primary button is hidden, so "Choose documents to restore" shows only Cancel. **Script bug:** the angle case clicks its third point under the first point instead of the vertex. **Harness bug:** forcing the main window to the foreground takes keyboard focus from the crop candidates popup. |
| 2026-11-29, fixes for that run (ARM64 `8B48…E6A5`, x64 `78BB…1B54`) | **210/210** on native ARM64 and emulated x64. The construction readout is measured before it is placed. Compact number boxes hide their spin and clear buttons; all three now show their widest value, and all three showed 0 DIP of text without the fix. "Restore selected" is always shown, stays open with a reminder when nothing is selected, and is tested in a real WPF-UI host. That test caught the subclass rendering without dialog chrome. Crop candidates gained accessible names, and the harness invokes them in the popup window through UIA. The angle case clicks below the vertex. The five failed desktop cases have not been rerun. |
| Same build (`8B48…E6A5`), developer desktop, all suites | **15/16** desktop cases passed, including the recovery chooser, detected crop, precise rotation and construction chain cases. The angle case now formed the intended L but read **270.0°**, because angles are oriented clockwise from the first leg and that leg pointed west. The script now drags the first leg westward to the vertex, so it points east, matching `AngleUsesAnOrientedReadoutAndRestoresTheReflexArc`. The Geometry suite has not been rerun with that change. |
| 2026-11-30, `41ae6d3` plus the [workflow review](workflow-review.md) changes, Windows 11 x64 | **226/226** Release MSTest cases on x64 (14 new). Removing the automatic outline failed two new cases; removing the post-apply fit failed the scenario case; removing the open-dialog check failed the Enter guard case. ARM64 and coverage were not rerun. |
| Same build, desktop | An isolated-profile UIA walkthrough (invokes and screenshots only) confirmed the outline, default crop, corrected size and announced ratio names. The new `detect-perspective-apply-with-enter` case registers with `-List`; it and real Enter/Esc input have **not run**. |

ARM64 coverage assembly SHA-256: `CCE96EF5FB3F657F55A77F1A92AEDF6EEFB0934BFF3C0DA83B89A06EFAAC2360`.
Emulated x64 component assembly: `1BC4584C6AAAF2711F605BCB09CEA6A247E1F834038B2E5B750E762478182D4F`.
Gesture-seam build: ARM64 `A1B5616C7AE97547D4796BDB10776DCDFBCD8A1DBC93F407D6EFFA2B1C08158B`,
emulated x64 `08345D178BB29858A9CB718F2DAF6371BE41A56C22ECAC8864727B7BDFD5895C`.

The new tests reproduced two defects that are now fixed: a detected perspective outline
could fail if Apply was clicked before layout, and formatted EXIF values could be
misread instead of using their typed values. An earlier concurrent x64 run had one crop
undo mismatch. The current full runs passed after a pre-Apply flush/assertion and better
diagnostics were added; the original mismatch has not been conclusively explained.
