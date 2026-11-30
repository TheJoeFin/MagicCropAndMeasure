# Workflow review: photo to corrected output

[Back to the roadmap](README.md) | [Coverage plan](coverage.md) | [Feature inventory](feature-inventory.md)

Review date 2026-11-30, branch `v2` after `41ae6d3`. The review read the workspace shell and editor code, then walked the
main path in the built x64 Release app with an isolated profile (`MAGICKCROP_PROFILE_ROOT`) on Windows 11 at 200%
scaling, using UI Automation invokes and screenshots only. No keyboard or mouse input was sent to the desktop.

## What the app is for

Magick Crop & Measure turns a photo of a flat subject into a straight, cropped image, and lets you measure, annotate
and export it. The main job is the one in its name: a page, sign, board or part photographed at an angle becomes a
square-on image, optionally calibrated so measurements read in real units.

## Key scenarios

Step counts are user actions after the app is open, counting a click, key chord or dialog confirmation as one.
The file picker is counted once.

### 1. Straighten a photographed page and export it (new user)

| Before | After |
|---|---|
| Open, choose file (2) | Open, choose file (2) |
| Transform › Perspective (2) | Transform › Perspective (2) |
| Ratio dialog: scroll, pick Letter, confirm (3) | Ratio dialog: Letter is suggested from the outline and selected; Enter (1). "Start with this ratio next time" skips it later |
| **Open Candidates, pick "Quad: 1" (2)** | Page is already outlined (0) |
| **Tick "Crop & set scale" (1)** | On by default and remembered (0) |
| Apply (1) | Enter or Apply (1) |
| Ctrl+E, Save, Save in picker, close preview (4) | Ctrl+E, Enter, Enter, close preview (4) |
| **15**, two of them undiscoverable | **10** the first time |

Before the change, a first-time user who missed step 4 corrected an arbitrary rectangle whose lower corners hung off a
16:9 image. One who missed step 5 got the page in the middle of a stretched, smeared table (4452 × 2618 px for the sample).
After Apply the status bar also kept the original 3264 × 1836 px, and the view did not refit to the new shape.

**Tests:** `PhotoToCorrectedDocumentNeedsOnlyPerspectiveAndApply` (outline, default crop, Enter path, pixels, status
size, fit), `PerspectiveFromDetectedDocumentAppliesSavedRatioAndCalibration`, `CrossingPerspectiveCornersWarnWithoutChangingTheDocument`,
`WithNothingDetectedTheCornersStartInsideAWideImage`. Desktop case `detect-perspective-apply-with-enter` is scripted but
**not run**.

### 2. Same task, repeated by a power user (default ratio set)

Before: Ctrl+O and pick, Alt+T P, Candidates, Quad: 1, tick crop (not remembered), Apply, Ctrl+E, choose JPEG
(not remembered), Save, Enter, close preview. That is about 13 actions, with four mouse trips.

After: Ctrl+O and pick, Alt+T P, Enter, Ctrl+E, Enter (JPEG remembered), Enter, close preview. That is 8 actions, all
keyboard except closing the preview. The default ratio turns to match each outline, so a Letter default also corrects
a landscape page.

**Tests:** `ExportOptionsStartFromTheRememberedChoicesAndReportNewOnes`,
`PerspectiveCropAndExportChoicesDefaultSensiblyAndAreRemembered`, `CropAfterPerspectiveIsRememberedForTheNextDocument`,
`EnterAppliesTheToolUnlessTypingInAMenuOrOnAButton`, `EnterDoesNotApplyTheToolBehindAnOpenDialog`,
`ReopeningPerspectiveKeepsAdjustedCornersUntilDetectionOrANewImage`, `RememberedLayersApplyOnlyToDocumentsThatHaveThem`.

### 3. Measure an object against a known reference

Photograph the object on a Letter or A4 sheet (or define a custom ratio with units), then run Perspective and Enter.
Because cropping is now on by default, the real-world ratio also sets the scale (0.01611 in/px on the sample). Press D
and drag. Readouts are in inches. Before, the default left the scale in pixels.

Without a reference sheet, draw a distance, click its label, and choose Set Real World Length. The Distance hint now
says so; before, that step was only discoverable through the label's tooltip.

**Tests:** perspective calibration tests above, calibrated shape readouts in `MeasurementOverlayTests`, and the
historical desktop distance/calibration case.

### 4. Quick crop

C, frame the crop, Enter, Ctrl+E, Enter, Enter. Detection still only lists candidates for Crop. A detected document is
a weaker guess for an ordinary crop than for perspective, so the rectangle is not moved. The view now refits after
the crop. **Tests:** `CropCancelApplyUndoAndRedoKeepTheExpectedPixels` and desktop `detect-crop-apply-and-save`.

### 5. Annotate and share

Use pen, arrow or text (P, T, or the Markup rail), then Ctrl+E. **Include markup** must be ticked on first use; the
choice is now remembered and offered again for documents that have markup. **Tests:** markup history and round-trip tests, export layer combinations, desktop `Markup` suite.

## Changes made

| Change | Why | Where |
|---|---|---|
| Perspective places its corners on the best detection (a constructed shape first); with no detection, 10% inside the image. Reopening on the same image keeps adjusted corners; Detect always re-places. | The headline feature's detection result was hidden behind a toggle, and the fallback corners assumed a 4:3 image. | `BeginPerspectiveAsync`, `RunTransformDetectionAsync` |
| Perspective Apply updates the image size. | The status bar and resize inputs read a stale size. | `ApplyButton_Click` |
| "Crop & set scale" defaults on and is remembered (`CropAfterPerspective`). | Uncropped output includes stretched edge pixels and skips calibration. | `AppSettingsService`, editor constructor |
| Enter applies the open transform or image tool; Transform › Apply active tool. Apply and Cancel tooltips show Enter and Esc. Enter is left alone while typing, in a menu, on a focused button, or while a dialog is open. | Keyboard-only flow; Escape already cancelled. | `WorkspaceShortcuts`, `EditorSurface.Workspace.cs`, `WorkspaceShell.CanExecute` |
| Fit the view after perspective and crop. | The result kept the old zoom and spilled out of view. | `ApplyButton_Click`, `ApplyCropButton_Click` |
| Export remembers format, quality and layer choices. A remembered layer is offered only when the document has that layer, since including a layer re-renders the image instead of writing its raster; exporting a plain photo does not forget the choice. Save is the default button and Esc cancels. The workspace reports "Exported name". | Every export restarted at PNG with layers off. | `SaveOptionsDialog`, `ExportPreferences`, `ExportImageCoreAsync` |
| Aspect-ratio list items are announced by name, for example "US Letter, 8.5 × 11 in". | Screen readers read "AspectRatioItem { Id = original, … }". | `AspectRatioRow.ToString` |
| The ratio dialog shows the outline beside the result and suggests a size from the outline's measured shape, preferring sizes chosen recently and the region's paper over a slightly closer one. Each size is listed once, documents first, with the orientation set by the outline and a warning when the result would turn the other way. Custom fields appear only for a custom size. One checkbox sets or clears the default, and a default turns to match each outline. Double-click or Enter accepts. The list adds US Legal, Tabloid, A3 and A5, photo prints and instant film, whiteboards and flip charts, and cards (ID/credit, business, index), each in the region's inch or metric version. Groups the user has not used start closed, and their headings open with a click, Enter or Space, or the arrow keys. Print, board and card sizes are suggested only after the user has picked that kind of size, because with cropping on a wrong same-shape size sets a wrong scale. The details say whether a choice sets the scale. | Letter and A4 were 9th–12th in a list showing three rows, the preview was invisible in light theme, the selected row's text lost contrast, and nothing related the choice to the corners. | `AspectRatioPicker`, `AspectRatioEstimator`, `AspectRatioCatalog`, `OrientDefaultRatioToOutline` |
| Shorter hints that name the key; the Distance hint explains calibration. | Hints were truncated or silent about the next step. | `UpdateWorkspaceOptionTitle` |

The legacy shell (`--legacy-workspace`) shares `EditorSurface` and the settings file. It gets the automatic outline
(Detect now also moves the corners), cropping on by default, the size fix, the fit, remembered export options, the
export dialog keys and the ratio names. Enter, the menu item, the hints, the key tooltips and the export notice are
workspace-only.

## Findings not addressed

In rough priority order:

1. **The ratio dialog's confirm button is hidden until something is selected** (WPF-UI hides a disabled primary button).
   A likely size is now preselected, but an outline that matches no listed size still opens with nothing selected.
2. **Include markup and measurements start off.** A first export after annotating silently drops the annotations.
   Consider defaulting each on when that layer has content.
3. **An 800 × 450 preview window opens after every export.** An InfoBar with Open folder / Show would interrupt less.
4. **The export picker starts in the last-used folder**, not the source image's folder. Which default suits more users
   is a product call.
5. **Perspective has no single-key shortcut.** Alt+T, P works.
6. **Perspective correction of a 6 MP photo takes several seconds on x64.** It distorts with Bestfit and then crops. With
   cropping on, distorting only the target region would be faster.
7. **Un-warp hides Apply until a candidate is chosen or detection is cancelled.** The candidates are behind the toggle,
   as Perspective's were.
8. **Dock tabs and panes are announced as "AvalonDock.Layout.LayoutDocument" and "AvalonDock.Layout.LayoutAnchorable".**
9. **The welcome screen does not say what the app does.** Disabled rail icons look enabled before a document opens.
10. **The first window is 1180 × 820 DIP at the OS default position.** At 200% it opened under the taskbar and hid the
    status bar. Consider centering and clamping to the work area.
11. **Some labels are jargon:** "Quad: 1", "Select a quadrilateral:", "Cancel Detection" and "Scale (unit/px)". Desktop
    scripts depend on "Quad: 1".
12. **Single-letter tool shortcuts still reach the editor while a dialog has focus**, for example C or D with a ratio
    list item focused, and so do Ctrl+Z and Ctrl+O. This predates the review; Enter now checks for an open dialog,
    and the other shortcuts could use the same check.

## Verification

- 226/226 MSTest cases, x64 Release: 14 new cases, plus a corrected-size check in an existing perspective test.
- Mutation checks:
  - Removing the automatic outline failed two new tests.
  - Removing the fit failed the scenario test.
  - Removing the dialog check failed `EnterDoesNotApplyTheToolBehindAnOpenDialog`.
- Isolated-profile UIA walkthrough of the rebuilt app:
  - The sample page was outlined as soon as the ratio was confirmed, and cropping was ticked.
  - Keyboard focus was on the window, not a button, so Enter would reach Apply.
  - Apply produced 2049 × 1583 px at 0.01611 in/px.
  - The ratio list announced names.
- **Not run:** real Enter/Esc input, the Save Options default button, and the new desktop case. The existing
  `cancel-export-then-save-jpeg` case uses "home down enter" in the format list. Confirm that Enter there closes the list
  without also triggering the now-default Save.
