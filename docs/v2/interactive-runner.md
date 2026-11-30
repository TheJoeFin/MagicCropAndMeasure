# Interactive Windows runner

[Coverage plan](coverage.md) | [Desktop test plan](review-fixes-test-plan.md) | [Desktop automation](../../UiTests/README.md)

The component suite drives editor gestures through `CanvasPointerEvent` with exact
coordinates and button state. It does not exercise WPF hit testing and routing, OS mouse
capture, focus, native dialogs, rendering, DPI or package activation. Those need the
`UiTests` suites on a real, unlocked desktop, and the installed-app rows of the desktop test
plan. Run them on a disposable interactive desktop, never on a developer's active one.

## Choose a runner

| Runner | Use it for | Limits |
|---|---|---|
| Windows Sandbox, driven by `winapp ... --on sandbox` | Local, disposable runs on a developer machine: real input, native pickers, unpackaged and installed builds. | One Sandbox per machine. It is reused, not discarded, so clean up between runs. Connecting can briefly take focus. Requires Windows 11 24H2 or later, virtualization, and the Windows Sandbox feature. |
| A dedicated VM or spare PC with a self-hosted GitHub Actions runner | Every candidate build, x64 and ARM64, theme and DPI matrices, MSIX install and upgrade. | Sign in automatically to a test account and start the runner at logon (`run.cmd`) in that session, not as a Windows service. Keep the screen unlocked and do not use the machine while it runs. |

`Run-UiTests.ps1` refuses a locked, non-interactive or Session 0 desktop and never changes the
theme, clipboard or file associations. That check also applies to hosted CI: a job that
cannot provide an unlocked interactive session fails rather than reporting a skipped pass.

## Enable Windows Sandbox

On 2026-11-29 the development machine (Windows 11 Pro ARM64, 26H2) had the hypervisor
running, but no Windows Sandbox client or `wsb` command. To enable it:

1. In an elevated terminal, run
   `dism.exe /Online /Enable-Feature /FeatureName:Containers-DisposableClientVM /All /NoRestart`.
2. Restart when convenient.
3. Open **Windows Sandbox** from Start once to complete the client setup.
4. Run `winapp target snapshot sandbox` and confirm that it reports the guest desktop.

## Run the desktop suites in the guest

The harness must run in the same session as the app. It checks the input desktop and focus
through Win32 calls, samples rendered pixels for contrast, holds a session-local mutex, and
starts each case with its own `MAGICKCROP_PROFILE_ROOT` and `TEMP`. Driving the guest from
the host cannot provide that. Push the scripts and a host-built app into the guest, run them
there, and pull the artifacts back.

Before adapting the runner, confirm these in the guest. Each is unverified:

1. **PowerShell 7.** The runner requires it. A clean Sandbox may only have Windows PowerShell
   5.1, so a portable `pwsh` may need to be pushed and installed with the scripts.
2. **The app build.** The runner builds with the .NET 10 SDK. In the guest, use a
   self-contained `win-arm64` or `win-x64` publish built on the host. This needs an option to
   run against a given executable instead of building. That option has not been added yet.
3. **WinApp UI inside the guest.** Check that `winapp ui --cli-schema` reports schema `1.0`
   for processes started in the guest, or install the same WinApp CLI version there.
4. **Per-case isolation.** Running the runner inside the guest keeps its `Process.Start`
   isolation. If cases are ever launched from the host with `winapp run --on sandbox`, first
   confirm that it can set per-process environment variables. Otherwise cases share the
   guest profile.
5. **Artifacts.** Pull `UiTests\artifacts` back with `winapp target pull sandbox`. Review
   native picker screenshots before sharing them.

Record the build, assembly hash, guest OS, architecture, theme, DPI and the result of each
case in the [coverage evidence log](coverage.md#evidence-log). A guest run is valid evidence
for that build only.

## Installed-app checks

Section 4 of the [desktop test plan](review-fixes-test-plan.md) covers published x64 and
ARM64, the installed MSIX, `.mcm` association, Photos Share, and upgrades from v1. Build and
sign the package on the host with the Visual Studio packaging tools. Trust the test
certificate only inside the guest or test VM, then install the package there. Use a
disposable account for association changes. When an environment is missing, record **Not
run** and the reason, not Pass.

## Still manual

Touch and stylus input, camera capture, Object Erase on supported hardware, and
screen-reader use need a hardware checklist. Display disconnection and long-running memory
and storage trends need a dedicated soak run.
