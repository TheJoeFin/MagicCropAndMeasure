# Magick Crop & Measure desktop UI tests

These tests drive the real, unpackaged WPF workspace with Windows UI Automation and actual
keyboard and mouse input. They use the same style of testing as Text Grab's desktop suite:
target a window owned by the test process, wait for observable UI states, and retain evidence
when something fails. They complement `MagickCrop.Tests` and the
[V2 manual test plan](../docs/v2/review-fixes-test-plan.md).

## Run

Use an unlocked Windows desktop with PowerShell 7, the .NET 10 SDK, and `winapp` on `PATH`
(`winapp ui --cli-schema` must report schema `1.0`, tested with WinApp CLI `0.8.0`). Keep the
desktop idle while the suite runs. Do not run it in a headless or Session 0 CI runner.

```powershell
pwsh -NoProfile -File .\UiTests\Run-UiTests.ps1
pwsh -NoProfile -File .\UiTests\Run-UiTests.ps1 -Suite Appearance,Editing -ExpectedTheme Dark
```

`-Suite` takes `Appearance`, `Documents`, `Editing`, or `Recovery`. `-ExpectedTheme Light`,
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
| `Appearance` | Welcome text and action names, visibility and non-overlap; sampled rendered text contrast; File/View access, split tool rail and active hint at the `460 × 480` DIP minimum. |
| `Documents` | Ctrl+O and the Windows file picker; warm forwarding and duplicate tab activation; recents and thumbnail persistence; dismissible error for a malformed project; canceled window exit versus canceled Close All; untouched calibrated projects stay clean. |
| `Editing` | Canvas distance drag, Ctrl+Z/Ctrl+Shift+Z, calibrated units and distance, real text input that must not trigger tools, Ctrl+S with archive verification and reopen, Ctrl+E through export options and the native picker with format, dimensions, and measurement overlay pixels checked. |
| `Recovery` | Autosave to the isolated profile, restart after forced termination, restore from the startup dialog, and save the restored measurement without changing the source. |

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
