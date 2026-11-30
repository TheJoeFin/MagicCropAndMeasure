# Magick Crop & Measure desktop UI tests

These tests drive the real, unpackaged WPF app with Windows UI Automation and actual
keyboard and mouse input. They use the same style of testing as Text Grab's desktop suite:
target a window owned by the test process, wait for observable UI states, and retain evidence
when something fails. They complement `MagickCrop.Tests` and the
[V2 manual test plan](../docs/v2/review-fixes-test-plan.md). See the
[coverage plan and evidence](../docs/v2/coverage.md) for what still needs coverage.

## Run

Use an unlocked Windows desktop with PowerShell 7, the .NET 10 SDK, and `winapp` on `PATH`
(`winapp ui --cli-schema` must report schema `1.0`, tested with WinApp CLI `0.8.0`). Keep the
desktop idle while the suite runs. Do not run it in a headless or Session 0 CI runner.
Use a disposable desktop, not your own: see the [interactive runner](../docs/v2/interactive-runner.md)
for Windows Sandbox and dedicated-runner setups.

```powershell
pwsh -NoProfile -File .\UiTests\Run-UiTests.ps1 -List
pwsh -NoProfile -File .\UiTests\Run-UiTests.ps1
pwsh -NoProfile -File .\UiTests\Run-UiTests.ps1 -Suite Appearance,Editing -ExpectedTheme Dark
```

`-List` verifies case registration and suite selection without building or starting the app.
`-Suite` takes `Appearance`, `Documents`, `Editing`, `Recovery`, `Transforms`, `Geometry`, `Markup`, or `Legacy`. `-ExpectedTheme Light`,
`Dark`, or `HighContrast` rejects a desktop that is not already configured that way. The
runner never changes themes, the clipboard, or file associations. For a display matrix,
repeat `Appearance` on desktops with the desired themes and display scales. Failure to
access the desktop or a required UI surface is an error, not a skipped pass.

Each case gets its own app profile, temporary folder, activation namespace, and copies
of synthetic fixtures. Native file dialogs are sent absolute fixture paths. Recovery
deliberately terminates only the workspace process the test started. The runner always
cleans up its own remaining app processes and exits nonzero on any failure.

## What is checked

| Suite | Real desktop assertions |
|---|---|
| `Appearance` | Welcome text and action names, visibility and non-overlap; sampled rendered text contrast; File/View access, folded split tool rail and active hint at the `460 × 480` DIP minimum. Other suites pick rail tools from one-click tiles when the window is tall enough to unfold the group, and otherwise from the flyout. |
| `Documents` | Ctrl+O and the Windows file picker; warm forwarding and duplicate tab activation; recents and thumbnail persistence; dismissible error for a malformed project; canceled window exit versus canceled Close All; untouched calibrated projects stay clean. |
| `Editing` | Canvas distance drag, Ctrl+Z/Ctrl+Shift+Z, calibrated units and distance, text input that must not trigger tools, Ctrl+S with archive verification and reopen, and Ctrl+E with PNG measurement pixels, options/picker cancellation, and JPEG encoding checks. |
| `Recovery` | Autosave and restart after forced termination; save a restored document without changing the source; defer, select one of two recovery copies, and cancel or confirm discard. |
| `Transforms` | Detect and apply a crop, verify saved pixels, then undo/redo; cancel and apply an aspect-locked resize; reset, cancel, apply and undo precise rotation. |
| `Geometry` | Draw angle, rectangle, circle, polygon, freehand length and both guides; undo/redo, save and reopen the geometry; verify construction edges share an endpoint and undo separately. |
| `Markup` | Draw a pen stroke, highlighter and arrow, erase only the pen stroke, and verify markup and measurement isolation and persistence through undo. |
| `Legacy` | Launch with `--legacy-workspace` and open a calibrated v1 `.mcm`; check that measurements and markup load and the input file remains unchanged. |

Contrast is sampled from rendered welcome text and the narrow-window angle hint, not
inferred from resource values. Bounds and accessible text checks cover the surfaces
listed above; ellipsized hints can still expose their complete text through UI Automation.
This is not a full accessibility audit. Screen-reader interaction, review of all
themes and zoom/scale configurations, MSIX and Explorer/Photos Share activation, device
input, and long-running stress remain in the manual plan.

## Artifacts

Each run prints its directory under `UiTests\artifacts` (override with `-ArtifactRoot`).
`environment.json` records the build, desktop theme and architecture. `results.json` and
`junit.xml` contain per-case outcomes, timing and window DPI. Case directories retain
screenshots, sampled contrast readings where applicable, isolated app logs and fixtures,
and best-effort `failure.png` and `failure-uia.json` for diagnosis. Inspect these before
rerunning a failing case. Artifact directories are gitignored; review native picker
captures for desktop-specific information before sharing them.
