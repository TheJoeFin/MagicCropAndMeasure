# Review fixes - v2 workspace hardening backlog

[Roadmap](README.md) | [Workspace design](workspace-design.md) | [04 - Workspace](04-workspace.md) | [05 - Release](05-release.md)

**Source:** Code review of branch `v2` at commit `eb662fe` (2026-11-28), after the workspace became the default. At that commit, all 64 tests passed (`-c Release -p:Platform=ARM64`). Four findings were confirmed by temporary probe tests that ran against the real shell and were then deleted. The other findings come from reading the code and are labeled that way.

**Scope:** Fix crashes, data-lifecycle problems, performance problems, and UX gaps found in the review. The P0 tasks should land before [V2-05-T1](05-release.md#test-to-know), and ideally before more users receive the default-on build. This list does not replace milestones 04 and 05. It feeds them.

## How to work this list

1. Pick one unchecked task whose **Depends on** tasks are done, and refer to it by ID, for example `Implement V2-R03 from docs\v2\review-fixes.md only.` Work P0 tasks in order. Within P1 and later tiers, order by readiness, but tasks that share **Touches** files conflict, so do them one at a time.
2. Read the task's section. Line numbers were correct at `eb662fe` and will drift, so find code by the symbol names given, not by line alone. Confirm the problem still exists before changing anything.
3. Keep each change small enough to review. Add the tests listed under **Done when**. A task that says "decision" needs the decision recorded in the [Progress log](#progress-log), and in the owning milestone doc if it changes a recorded contract.
4. Leave the legacy shell (`MainWindow`, `--legacy-workspace`) behaving as it does today unless a task says otherwise. Keep `.mcm` compatible: `metadata.json`, `measurements.json`, `image.jpg`, the legacy defaults, and the coordinate basis.
5. When done, tick the task's box in the [Checklist](#checklist) and add a Progress log row with the commit, the commands run, the results, and the next unblocked task. Don't tick a box or a checkpoint for checks that were not run.

### Build and test

```powershell
dotnet build .\MagickCrop\MagickCrop.csproj -c Release -p:Platform=ARM64
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=ARM64
# CI (.github/workflows/pr-ci.yml) runs the tests with -p:Platform=x64; use the platform that matches the host.
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=ARM64 --filter "FullyQualifiedName~WorkspaceShellTests"
```

### Test conventions already in the suite

- WPF tests run on the shared STA dispatcher: `WpfTestDispatcher.Run(async () => { ... })` (`MagickCrop.Tests/WpfTestDispatcher.cs`).
- Isolate storage with `new WorkspaceShell(new WorkspaceStorage(scratch))`, where `scratch = Directory.CreateTempSubdirectory(...)`. Delete it in `finally`.
- The fixtures in `Fixtures/V1/` are `calibration-v1.mcm`, `legacy-defaults.mcm`, `calibration-source.png`, and `calibration-resized.png`.
- Before closing a shell in a test, save its dirty tabs so the close prompt (a `ContentDialog`) never opens. See the `finally` blocks in `WorkspaceShellTests.cs`, which call `tab.Session.SaveAsync(Path.Combine(scratch, ...), recovery: false)`.
- Mark classes that touch the shell `[DoNotParallelize]`.

## Checklist

The user approved implementing all fixes before desktop sign-off. The [desktop test plan](review-fixes-test-plan.md) collects the remaining checks. An open item with implementation evidence below still needs the listed desktop result or measurement.

Labels: **v2 regression** = introduced by the v2 workspace. **pre-existing** = also on `main`. **unverified** = a plausible risk that has not been reproduced. **opportunity** = an improvement, not a defect.

### P0 - Blocks keeping v2 as the default

- [x] **V2-R01 - Stop format errors from crashing the app.** v2 regression, confirmed by probe.
- [x] **V2-R02 - Treat untouched file-backed images as clean.** v2 regression, confirmed by probe.
- [ ] **V2-R03 - Give recovery files a lifecycle: ownership, cleanup, and a restore prompt.** v2 regression, from code. Implemented; crash/restart prompt pending (V2-R-T1).
- [ ] **V2-R04 - Don't let background recovery writes block Save or Close.** v2 regression, from code. Implemented; opening a stored-image archive in the v1 build pending (V2-R-T1).
- [ ] **V2-R-T1 - Checkpoint: P0 verified on the desktop.**

### P1 - Performance and resource lifetime

- [x] **V2-R05 - Reuse the decoded image when undo/redo doesn't change it.** v2 regression, from code.
- [ ] **V2-R06 - Cut the cost of capturing a commit on every input.** v2 regression, from code.
- [x] **V2-R07 - Bound history and release scratch images.** v2 regression plus pre-existing temp leak, from code.
- [ ] **V2-R08 - Cache annotated export renders in the Save Options dialog.** v2 regression plus pre-existing, from code.
- [ ] **V2-R09 - Cut per-tab overhead and measure tab memory.** v2 regression, from code.
- [ ] **V2-R-T2 - Checkpoint: resource and timing comparison.**

### P2 - UX

- [ ] **V2-R10 - Send Explorer/Share opens to the running workspace and open every argument.** Approved and implemented; desktop activation pending.
- [ ] **V2-R11 - Add keyboard shortcuts.** Opportunity, plus one v2 bug (Ctrl+Shift+Z undoes).
- [x] **V2-R12 - Give tool rail icons distinct glyphs and make common tools one click.** Opportunity.
- [x] **V2-R13 - Show tool instructions inline.** Opportunity.
- [ ] **V2-R14 - Rework recents.** v2 regression in labels and thumbnails, plus opportunity.
- [x] **V2-R15 - Show failures prominently.** Opportunity.
- [x] **V2-R16 - Make Close All close the tabs the user approved.** v2 behavior, from code.
- [x] **V2-R17 - Show open progress while another tab is active.** v2 regression, from code.

### P3 - Architecture and cleanup

- [x] **V2-R18 - Make the active tool explicit editor state.** v2 debt. Legacy sidebar removal remains V2-05E.
- [x] **V2-R19 - Remove the docking spike from the test build.** v2 debt.
- [x] **V2-R20 - Refresh CLAUDE.md and clear the warning nits.** Cleanup.
- [ ] **V2-R-T3 - Checkpoint: rerun the V2-04-T2 parity comparison.**

### P4 - Needs a decision, or not yet verified

- [x] **V2-R21 - Stop generation loss and alpha loss in the working image.** Lossless workspace images, JPEG archives.
- [ ] **V2-R22 - Do a light-theme and high-contrast pass.** Unverified.

---

## P0 - Blocks keeping v2 as the default

### V2-R01 - Stop format errors from crashing the app

**Label:** v2 regression. Confirmed by probe on `eb662fe`.

**Evidence (probe results):**

| Probe | Result |
|---|---|
| `shell.OpenAsync(path)` where `path` is a `.mcm` containing the text `not a zip` | `System.IO.InvalidDataException: Central Directory corrupt.` escaped `OpenAsync` |
| `layout-v1.xml` set to `<MagickCropWorkspace version="2"><LayoutRoot/></MagickCropWorkspace>`, then `shell.RestoreLayout()` | `InvalidDataException: This workspace layout version is not supported.` escaped |
| `Recovery\broken.mcm` containing `not a zip`, then `storage.GetRecents().ToList()` | `InvalidDataException: Central Directory corrupt.` escaped |

**Root cause:** `System.IO.InvalidDataException` derives from `SystemException`, not `IOException`. These exception filters let it through:

- `WorkspaceShell.IsFileFailure`, `WorkspaceShell.xaml.cs:629-630`, used at `:134` (OpenAsync), `:223` (ExecuteAsync), `:275` (SaveAsync), `:400` (recovery), `:512`, and `:527`
- `WorkspaceShell.RestoreLayout`, `WorkspaceShell.xaml.cs:542-543`
- `WorkspaceShell.UpdateRecents`, `WorkspaceShell.File.cs:43`
- `MagickCropMeasurementPackage.ReadProjectName`, `MagickCropMeasurementPackage.cs:100`
- `App.HandleShareAsync`, `App.xaml.cs:129`

The exception comes from `ZipFile.OpenRead` on any truncated or non-zip file. Our own code also throws it: `ReadArchive` when `image.jpg` is missing (`MagickCropMeasurementPackage.cs:69`), `WriteArchive` (`:54`), and `WorkspaceDockHost.Restore` (`WorkspaceDockHost.cs:148`, `:310`).

**How it crashes:**

- **The `Run` command.** `AsyncRelayCommand` uses its default options, without `FlowExceptionsToTaskScheduler`, so it rethrows on the dispatcher.
- **`async void` handlers.** `OnWorkspaceDrop` (`WorkspaceShell.File.cs:121`), `App.OpenActivatedFile` (`App.xaml.cs:57`), and `App.HandleShareAsync` (`App.xaml.cs:91`) have nowhere to send the exception.
- **`FirstLoad`.** It calls `RestoreLayout()` (`WorkspaceShell.xaml.cs:78`) and `UpdateRecents()` (`:79`). A bad layout file or recovery file stays on disk, so **the app crashes on every launch** until the file is deleted.
- **No last-resort handler.** `App` registers no `DispatcherUnhandledException`, `TaskScheduler.UnobservedTaskException`, or `AppDomain.UnhandledException` handler. That gap predates v2, but v2 makes it reachable.

**Fix:**

1. Add `InvalidDataException` to `IsFileFailure`. Consider adding `NotSupportedException` too, which `System.Text.Json` can throw.
2. In `ReadProjectName`, catch `InvalidDataException` as well. Make `GetRecents` skip a bad entry and keep going rather than abort the listing.
3. In `RestoreLayout`, catch every non-fatal exception, since the layout is only a preference. Exclude `OutOfMemoryException` and similar critical types. Keep setting `layoutCanAutosave = false` on failure, so a layout written by a newer build isn't overwritten. That keeps today's "fall back without rewriting" behavior.
4. In `App.HandleShareAsync`, add `InvalidDataException`, `ArgumentException`, and `JsonException` to the filter.
5. Add last-resort handlers in `App`:
   - Log to `Trace` and to a file under `%LOCALAPPDATA%\MagickCrop\Logs`.
   - Show a short error dialog.
   - **Decision:** set `e.Handled = true` to keep the process, and the other tabs, alive. Recovery snapshots exist, so continuing is less harmful than losing every tab. Record the decision.
   - Log `UnobservedTaskException` as well.
6. Check that a failed open leaves no stale entry in `WorkspaceShell.tabs` and no subscribed handlers. `WorkspaceDocuments.OpenAsync` already disposes the session, and the shell's load callback calls `editor.DetachDocument()`.

**Regression tests to add** (adapted from the probes; put them in `WorkspaceShellTests` or a new `[DoNotParallelize]` class):

```csharp
[TestMethod]
public void CorruptProjectOpenReportsFailureWithoutThrowing()
{
    WpfTestDispatcher.Run(async () =>
    {
        string scratch = Directory.CreateTempSubdirectory("MagickCrop-Corrupt-").FullName;
        string bad = Path.Combine(scratch, "broken.mcm");
        File.WriteAllText(bad, "not a zip");
        var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
        try
        {
            Assert.IsFalse(await shell.OpenAsync(bad));
            Assert.IsEmpty(shell.DockHost.Tabs);
        }
        finally
        {
            shell.Close();
            Directory.Delete(scratch, recursive: true);
        }
    });
}

[TestMethod]
public void UnsupportedLayoutVersionFallsBackWithoutThrowingOrOverwriting()
{
    WpfTestDispatcher.Run(() =>
    {
        string scratch = Directory.CreateTempSubdirectory("MagickCrop-Layout-").FullName;
        var storage = new WorkspaceStorage(scratch);
        const string future = "<MagickCropWorkspace version=\"2\"><LayoutRoot/></MagickCropWorkspace>";
        File.WriteAllText(storage.LayoutPath, future);
        var shell = new WorkspaceShell(storage);
        try
        {
            shell.RestoreLayout(); // must not throw
            shell.Close();
            Assert.AreEqual(future, File.ReadAllText(storage.LayoutPath));
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
        return Task.CompletedTask;
    });
}

[TestMethod]
public void CorruptRecoveryFileIsSkippedInRecents()
{
    string scratch = Directory.CreateTempSubdirectory("MagickCrop-Recents-").FullName;
    try
    {
        Directory.CreateDirectory(Path.Combine(scratch, "Recovery"));
        File.WriteAllText(Path.Combine(scratch, "Recovery", "broken.mcm"), "not a zip");
        _ = new WorkspaceStorage(scratch).GetRecents().ToList(); // must not throw
    }
    finally
    {
        Directory.Delete(scratch, recursive: true);
    }
}
```

Also add a layout case with no document pane: a valid envelope whose `LayoutRoot` has only an anchorable pane. Add a case for an archive without `image.jpg` (a valid zip that holds only `metadata.json`).

**Done when:**
- The tests above pass, along with the full suite.
- Opening a corrupt `.mcm` shows a failure message (see V2-R15) and leaves the other tabs untouched.
- A bad layout or recovery file no longer stops the app from launching.
- The last-resort handler decision is recorded in the Progress log.

**Touches:** `Workspace/WorkspaceShell.xaml.cs`, `Workspace/WorkspaceShell.File.cs`, `Services/WorkspaceStorage.cs`, `Models/MeasurementControls/MagickCropMeasurementPackage.cs`, `App.xaml.cs`, tests.
**Depends on:** none.

---

### V2-R02 - Treat untouched file-backed images as clean

**Label:** v2 regression. Confirmed by probe: opening `Fixtures/V1/calibration-source.png` gives `Session.IsDirty == true` straight away.

**Root cause:** `EditorSurface.LoadDocumentAsync` calls `session.Initialize(package, isSaved: project && !recovery)` (`EditorSurface.Document.cs:89`). `EditorDocumentSession.IsDirty` is `saved?.HasSameContents(current) != true` (`EditorDocumentSession.cs:46`), and `saved` is null for images. `NeedsRecovery` (`:47`) follows `IsDirty`.

**User-visible effects:**
- The tab title shows ` *` the moment a photo opens (`WorkspaceTab.Title`).
- Closing an untouched photo asks "Save changes?" (`WorkspaceDocuments.ApproveCloseAsync`, `WorkspaceDocuments.cs:89-102`).
- Within 5 seconds, `RecoverDirtyTabs` (`WorkspaceShell.xaml.cs:384-411`, then `WorkspaceStorage.RecoverAsync`, `:17-25`) writes a full recovery `.mcm` containing an image copy for **every** opened photo. Those files then show up in Recent as "(recovery)".

**Fix:**

1. Add a clean checkpoint that is separate from the explicit-save checkpoint, so the meaning of `SavedRevision` doesn't change; existing tests depend on it. For example, `Initialize(package, InitialState state)` with `SavedProject`, `CleanImage`, and `Unsaved`, and base `IsDirty`/`NeedsRecovery` on `cleanCheckpoint ?? saved`. `ExplicitSavePath` stays null for images, so Save still runs Save As.
2. **Decision (record it):**
   - File-backed images (`WorkspaceOpenKind.File`, not `.mcm`) start clean.
   - `WorkspaceOpenKind.TemporaryImage` (paste, Camera, Share bitmap) stays dirty, because its input file is deleted after load (`WorkspaceDocuments.OpenAsync` `finally`, `:54-55`) and the only copy is scratch.
   - Recovery opens stay dirty.
3. Undoing back to the clean snapshot should make the document clean again. `HasSameContents` already compares contents.

**Done when:**
- A test opens `calibration-source.png` and sees `IsDirty == false`.
- The photo **stays** clean after the editor is mounted and laid out, after fit-to-view, and after a no-op `FlushDocumentEdits()`, such as a canvas mouse-up or key-up with no edit. The probe only checked right after `OpenAsync`, in a shell that was never loaded. The clean checkpoint comes from the load package, but later flushes compare against the package built from the editor (`BuildWorkspacePackage`). This check catches any basis or metadata mismatch between the two. Mount the shell the way `CompactChromeFitsMinimumWidthAndRailTracksTheActiveDocument` does, using `DetachShellRoot` and an `HwndSource`.
- After the test adds a distance, `IsDirty` is true. After Undo, it is false again.
- `ApproveCloseAsync` on the untouched photo returns true without calling `ask`.
- `storage.RecoverAsync(session)` on an untouched photo writes nothing to `Recovery\`.
- A pasted image (`OpenAsync(tempCopy, WorkspaceOpenKind.TemporaryImage)`) is still dirty.
- `EditorDocumentSessionTests` still pass, with no `SavedRevision` semantics changed.

**Touches:** `Services/EditorDocumentSession.cs`, `EditorSurface.Document.cs`, tests.
**Depends on:** none. Land it before V2-R03.

---

### V2-R03 - Give recovery files a lifecycle: ownership, cleanup, and a restore prompt

**Label:** v2 regression, from code.

**Evidence:**
- Every session gets a new `RecoverySlot = Guid.NewGuid()` (`EditorDocumentSession.cs:35`).
- `WorkspaceStorage.ForgetRecovery` deletes only `Recovery\<that slot>.mcm` (`WorkspaceStorage.cs:27-30`). It is called only after a save (`WorkspaceShell.xaml.cs:271`) and on close (`:315`).
- Opening a recovery entry creates a new session with a new slot, and **the file that was opened is never deleted.** It stays listed as "(recovery)" even after the user saves the project.
- `GetRecents` lists recovery files ahead of real recents (`WorkspaceStorage.cs:46-54`), and the welcome screen shows at most 16 entries (`WorkspaceShell.File.cs:35-38`). Orphans therefore push real recents out, and nothing limits how many pile up on disk.
- There is no startup prompt. After a crash, the user has to notice "(recovery)" in Recent.
- **Multi-process constraint:** every running v2 process writes into the same `Workspace\Recovery\` folder (see [03 handoff](03-document-lifetime.md#exit-gate): "Preview processes use independent recovery slots"). Cleanup and prompts must never touch a file that a live process owns.
- **Legacy constraint:** legacy recents also open as `WorkspaceOpenKind.Recovery` (`WorkspaceShell.File.cs:37`), and their packages live in `%LOCALAPPDATA%\MagickCrop\Projects`. Never delete those. Milestone 05 requires keeping recovery data the legacy shell uses.

**Fix:**

1. **Ownership.**
   - Write recovery to `Recovery\<processId-guid>\<slot>.mcm`.
   - Hold `Recovery\<processId-guid>\owner.lock` open with `FileShare.None` for the life of the process.
   - A folder whose lock can be acquired is orphaned. Treat flat `Recovery\*.mcm` files written by earlier builds as orphaned too.
   - Release the lock and delete the folder on a clean exit.
2. **Track the source.** When a session opens with `WorkspaceOpenKind.Recovery` **and** the path is under `WorkspaceStorage`'s recovery root, store it on the session, for example as `RecoveredFrom`. Never set it for paths outside that root.
3. **Clean up.** Delete `RecoveredFrom` after a successful explicit save, and after the user chooses Discard on close. Keep it if the close is canceled or the save fails. Record the Discard decision.
4. **Startup prompt.** If orphaned recovery files exist, offer "Restore N unsaved documents?" with three choices:
   - **Restore all:** opens them through `OpenAsync(path, WorkspaceOpenKind.Recovery)`.
   - **Choose:** lets the user pick which to restore.
   - **Discard:** asks for confirmation, then deletes.

   Take recovery files out of the general Recent list, or give them their own group. Coordinate this with V2-R14.
5. Never auto-delete recovery data without a user action.

**Done when:** tests cover each of these:
- Opening a recovery file and then saving deletes the source file.
- Discarding deletes it.
- Canceling the close keeps it.
- A legacy recent package is never deleted.
- A recovery folder whose `owner.lock` is held by another open handle is not listed as orphaned.
- The startup orphan listing ignores the current process's own folder.
- V2-R01's `CorruptRecoveryFileIsSkippedInRecents` is updated so it still puts a corrupt file where the new code reads recovery: flat `Recovery\*.mcm` from older builds, an orphaned `Recovery\<process>\` folder, or both. It must still check that the listing or prompt skips the file without throwing. The test should not keep passing just because recovery entries no longer appear in Recent.
- Crashing with one dirty tab, then restarting, shows the prompt. This one is manual and part of V2-R-T1.

**Touches:** `Services/WorkspaceStorage.cs`, `Services/EditorDocumentSession.cs`, `Workspace/WorkspaceShell.xaml.cs`, `Workspace/WorkspaceShell.File.cs`, tests.
**Depends on:** V2-R01 (bad recovery files must not throw) and V2-R02 (fewer needless recoveries). Coordinate the shared folder layout with V2-R07's temp sweep, which uses the same lock pattern.

---

### V2-R04 - Don't let background recovery writes block Save or Close

**Label:** v2 regression, from code.

**Evidence:**
- The recovery timer ticks every 5 seconds (`WorkspaceShell.xaml.cs:65-66`, `RecoverDirtyTabs` `:384-411`). It calls `session.SaveAsync(..., recovery: true)`, and the write runs inside `RunSnapshotOperationAsync` (`EditorDocumentSession.cs:205-224`), which marks the session busy.
- While the session is busy:
  - `CanExecute` returns false for Save, Save As, Export, and Close (`WorkspaceShell.xaml.cs:245`).
  - Ctrl+S in `OnHostKeyDown` (`:605`) therefore isn't handled and **does nothing, silently**.
  - `CloseTabsAsync` refuses with "A document operation is still pending" (`:284`), and `ApproveCloseAsync` returns false (`WorkspaceDocuments.cs:92`).
  - The window close button goes through `OnClosing` → `CloseWindowAsync` and is refused the same way.
- Each recovery write rewrites the whole package, image included. The image entry also goes through full deflate compression (`MagickCropMeasurementPackage.cs:62`, `archive.CreateEntryFromFile(image, ImageFileName)`), which gains nothing on JPEG. Large images therefore stay busy longer and more often.

**Fix:**

1. Track recovery writes separately from user operations, for example a `Task? recoveryWrite` on the session. Explicit Save, Save As, Close, and Export should **await** an in-flight recovery write and then continue, not refuse. Exclude recovery writes from the busy state the UI sees. Keep the existing rule of one operation at a time for user operations, like export or save.
2. Write the image entry with `CompressionLevel.NoCompression`, for example `archive.CreateEntryFromFile(image, ImageFileName, CompressionLevel.NoCompression)`. This is still a standard zip. Verify it with `V1PackageFixtureTests`, and by opening a saved file in the legacy build from `main`.
3. Optional: debounce recovery. Write after about 2-3 seconds of idle time, and no more than once per interval while editing continues.
4. If a shortcut's command can't run, report why instead of dropping it silently (see V2-R15).

**Done when:**
- **Save test.** Start a slow recovery write through `session.SaveAsync(path, recovery: true, write: slowDelegate)`; the `write` parameter already exists for injection. Then run the shell's Save. It finishes after the recovery write, the file exists, and `SavedRevision` advances.
- **Close test.** Close during a recovery write succeeds once the write finishes.
- `V1PackageFixtureTests` and the v1 round-trip tests pass.
- **Manual check.** An archive with a stored image entry opens in the legacy build. Record the result.

**Touches:** `Services/EditorDocumentSession.cs`, `Services/WorkspaceStorage.cs`, `Services/WorkspaceDocuments.cs`, `Workspace/WorkspaceShell.xaml.cs`, `Models/MeasurementControls/MagickCropMeasurementPackage.cs`, tests.
**Depends on:** V2-R02 and V2-R03, which touch the same session and storage code.

---

### V2-R-T1 - Checkpoint: P0 verified on the desktop

After V2-R01 through V2-R04, run:

1. The full test suite, including the new tests.
2. The [first end-to-end demo](README.md#first-end-to-end-demo), which is V2-04-T1.
3. Manual checks:
   - Drag a corrupt `.mcm` onto the window, and open one from Explorer. Neither may crash.
   - Set the layout file to `version="2"` and start the app. It must start with the default panes.
   - Open an untouched photo and close it. There should be no prompt.
   - Make an edit and kill the process from Task Manager. On restart, the restore prompt appears.
   - Restore the document and save it. The recovery entry disappears.
   - In a large image (20 MP or more), drag a measurement and press Ctrl+S immediately. The save succeeds.

The user approved completing implementation before this desktop gate. Follow [cases 1.1–1.7](review-fixes-test-plan.md#1-data-safety-and-recovery-v2-r-t1-and-v2-04-t1) and record results before desktop sign-off.

---

## P1 - Performance and resource lifetime

Before tuning, take numbers with `MagickCrop.Tests/Fixtures/V1/Measure-DesktopBaseline.ps1` (see [00-baseline](00-baseline.md)) or a simple Stopwatch harness. Record the before and after numbers.

### V2-R05 - Reuse the decoded image when undo/redo doesn't change it

**Label:** v2 regression, from code.

**Evidence:** `EditorSurface.RestoreDocumentHistory` (`EditorSurface.Document.cs:276-295`) decodes `new MagickImage(next.ImagePath)` and calls `ToBitmapSource()` **on the UI thread on every undo and redo** (`:289-291`). It does this even when the step only changed a measurement and the image path is the same. The session already counts `ImageRevision` (`EditorDocumentSession.cs:111-118`).

**Fix:**
1. If `next.ImagePath` equals the current `ViewModel.ImagePath`, reuse `MainImage.Source` and skip the decode.
2. When the image did change, consider decoding off the UI thread (`Task.Run`, then `Freeze`). That requires making the history move async: `MainWindowViewModel.WorkspaceMoveHistory` is an `Action<bool>`. Mark the editor busy while it loads, and block re-entrant undo.

**Done when:**
- A test adds a distance to `calibration-v1.mcm`, then runs Undo and Redo. `MainImage.Source` stays the same instance (`ReferenceEquals`) across steps that only touch measurements.
- Undoing an image change, such as a rotate, still swaps the image.
- The existing history tests pass.

**Touches:** `EditorSurface.Document.cs`, possibly `ViewModels/MainWindowViewModel.cs`.
**Depends on:** none.

### V2-R06 - Cut the cost of capturing a commit on every input

**Label:** v2 regression, from code.

**Evidence:**
- **Every input queues a commit.** `QueueDocumentCommit` runs on every mouse-up and key-up, including handled events (`EditorSurface.Document.cs:95-97`, `:191-194`; `EditorSurface.Workspace.cs:335-339`).
- **Each commit rebuilds and serializes the whole document.** `FlushDocumentEdits` (`EditorSurface.Document.cs:259-274`) calls `BuildWorkspacePackage` (`:173-189`), which walks every overlay control through `BuildCurrentPackage`. The `EditorDocumentSnapshot` constructor then serializes the metadata and measurements to JSON (`EditorDocumentSnapshot.cs:262-270`).
- **A change serializes twice.** When something changed, `EditorDocumentSession.Commit(package)` (`:86-97`) serializes it a second time.
- **Every `CreatePackage()` re-reads JSON.** It deserializes the JSON again on each call.

**Fix:**
1. Add `Commit(EditorDocumentSnapshot)` so each commit serializes once.
2. Skip queuing a commit for key-ups of modifier-only or navigation keys, and for mouse-ups that didn't end a gesture. Measure first, so you know it matters.
3. Measure with a markup-heavy project, for example about 2,000 ink strokes plus 50 measurements. Record the time per commit before and after.

**Done when:** each commit serializes once (by inspection or a counter), the measurements are recorded, and all behavior tests pass.

**Touches:** `EditorSurface.Document.cs`, `Services/EditorDocumentSession.cs`, `Models/EditorDocumentSnapshot.cs`.
**Depends on:** none. Conflicts with V2-R05 and V2-R07 in the session and document files, so do them one at a time.

### V2-R07 - Bound history and release scratch images

**Label:** v2 regression (no history cap, images kept until close). The temp leak after a crash predates v2. From code.

**Evidence:**
- The undo and redo stacks have no limit (`EditorDocumentSession.cs:13-14`).
- `redo.Clear()` (`:94`) drops snapshots, but their image files stay on disk.
- `temporaryImages` are deleted only in `DisposeAsync` (`:237-238`).
- Image operations write their output to the **root** of `%TEMP%` through `MagickExtensions.WriteToTempFileAsync` and `WriteToTempFile` (`MagickExtensions.cs:42-82`). Callers include `EditorSurface.xaml.cs:1108, 3123, 3208, 3582, 3939, 4220, 4568, 4753`, `MainWindowViewModel.cs:465`, and `ObjectEraseHelper.cs:167`.
- The session adopts those files through `TrackWorkingImage` (`EditorDocumentSession.cs:64-70`).
- After a crash, both the session scratch folders (`MagickCrop-Editor-*`, `:16`) and the loose temp images are left behind. Nothing cleans them up at startup.

**Fix:**
1. **Cap history depth** and drop the oldest steps. **Decision:** the cap, for example 100 steps or a byte budget. Record it.
2. **Count references to images.** An image path is live while it is referenced by any of these:
   - `current`, `saved`, or `recovered`
   - any undo or redo snapshot
   - the editor's `projectedSnapshot`
   - a snapshot pinned by an operation that is still running (`RunSnapshotOperationAsync`)
   - **the editor's `ViewModel.OriginalFilePath`, when that file is in scratch.** Reset to Original (`ResetToOriginalAsync`, `EditorSurface.xaml.cs:1832`, then `ResetWorkspaceImageAsync`, `EditorSurface.Document.cs:104`) reads this path. For `.mcm` opens, `LoadDocumentAsync` sets it to the first working image (`EditorSurface.Document.cs:78`), and for TemporaryImage opens the shell sets it to `target.Snapshot.ImagePath` (`WorkspaceShell.xaml.cs:107`). Both files live in scratch. Once a save replaces `saved` and the history cap drops the first snapshot, nothing else refers to that file. Without this entry, reference counting would delete it and Reset to Original would break.

   Delete an image as soon as it is unreferenced. Never delete `SourcePath`, `ExplicitSavePath`, or anything outside the scratch locations; keep the guard in `TrackWorkingImage`.
3. **Write new working images to the session's scratch folder.** Give the image pipeline a scratch-path provider, for example through `IMainWindowView` or `EditorSurface`, so `WriteToTempFileAsync` writes into the session's `temporaryDirectory` when a session exists. The legacy shell keeps its current behavior.
4. **Sweep at startup.** Delete `%TEMP%\MagickCrop-Editor-*` folders that are older than 24 hours and that no live process owns. Use the lock-file pattern from V2-R03.

**Done when:**
- After cap + N commits, only cap undo steps remain.
- Images dropped from history are deleted, and the current and saved images remain.
- A pinned export snapshot keeps its image until the export finishes. Use the existing export pattern in `EditorDocumentSessionTests`.
- Open `calibration-v1.mcm`, Save, and make cap + 1 image edits. Reset to Original still succeeds. Repeat with a pasted image (`WorkspaceOpenKind.TemporaryImage`).
- The sweep skips locked folders.
- If the baseline script is available, compare its close-cycle temp-file counters before and after.

**Touches:** `Services/EditorDocumentSession.cs`, `Helpers/MagickExtensions.cs`, image-operation callers, `App.xaml.cs` (for the sweep), tests.
**Depends on:** V2-R03 for the lock pattern. Conflicts with V2-R06.

### V2-R08 - Cache annotated export renders in the Save Options dialog

**Label:** v2 regression (a whole new editor for each estimate) plus pre-existing (a render for each estimate). From code.

**Evidence:**
- `ExportImageCoreAsync` (`EditorSurface.xaml.cs:1262-1284`) passes a `render` delegate to the size estimate.
- `EstimateSavedImageSizeAsync` (`:1357-1378`) calls `render(options)` for **every** estimate that includes an overlay layer. It then PNG-encodes the result on the UI thread (`:1372-1373`, `EncodeBitmapAsPng` `:1394-1401`).
- In the workspace, `render` is `RenderDocumentSnapshot` (`EditorSurface.Document.cs:28-46`). Each call constructs a complete new `EditorSurface` and decodes the full image.

**Fix:**
1. For the dialog's lifetime, cache the rendered frozen `BitmapSource` and its PNG bytes, keyed on (`IncludeMarkup`, `IncludeMeasurements`). Reuse the cache for the final write.
2. Move the PNG encode into `Task.Run`, which needs the bitmap frozen.
3. Release the cache when the export finishes.

**Done when:**
- A test shows that repeated estimates with the same layer flags render once. A small internal cache class makes this testable.
- Export bytes are unchanged for all four layer combinations; the existing detached-export tests in `EditorDocumentSessionTests` cover this.
- Before and after estimate timings for a large image are recorded.

**Touches:** `EditorSurface.xaml.cs` (export region), `EditorSurface.Document.cs`.
**Depends on:** none.

### V2-R09 - Cut per-tab overhead and measure tab memory

**Label:** v2 regression, from code.

**Evidence:**
- Each tab builds a complete `EditorSurface`, including the legacy sidebar from the 2,694-line `EditorSurface.xaml`, which the workspace keeps hidden.
- `CheckObjectEraseAvailability` runs `ObjectEraseHelper.IsSupported()` again for every tab on first load (`EditorSurface.xaml.cs:339-343`, `:356-372`).
- Each tab also keeps a full-resolution `BitmapSource` decoded, plus histogram and minimap data.

**Fix:**
1. Cache the support probe for the whole process, for example as `static readonly Lazy<Task<bool>>`.
2. Measure private bytes and working set with 1, 5, and 10 tabs of a large photo (24 MP or more), and record the numbers.
3. **Decision after measuring:** if memory grows a lot, release the decoded bitmap, histogram, and minimap of inactive tabs, and decode again on activation. Feed the numbers into the V2-05B budgets.

**Done when:** the probe runs once per process, the measurements are recorded, and the decision is recorded.

**Touches:** `EditorSurface.xaml.cs`, possibly `Workspace/WorkspaceShell.xaml.cs` (activation).
**Depends on:** none.

### V2-R-T2 - Checkpoint: resource and timing comparison

After the P1 tasks, rerun the measurements from V2-R05 through V2-R09 and the baseline close-cycle capture. Confirm that the following are no worse than at `eb662fe`, and note any improvements:
- Undo latency
- Commit cost
- Export estimate time
- Temp-file count after close
- Per-tab memory

Record everything in the Progress log.

---

## P2 - UX

Start these after V2-R-T1 passes. Several of them share `Workspace/WorkspaceShell.xaml` and `WorkspaceShell.xaml.cs`, so do them one at a time.

### V2-R10 - Send Explorer/Share opens to the running workspace and open every argument

**Label:** opportunity. This changes the earlier activation decision. The user approved forwarding within the workspace; the [03 handoff](03-document-lifetime.md#exit-gate) records the replacement policy.

**Evidence:** `App.OnStartup` opens only the first argument that exists (`App.xaml.cs:33`, `e.Args.FirstOrDefault(File.Exists)`). Every Explorer or Share activation starts a new process and window. Tabs exist, but the most common entry point never uses them.

**Fix:**
1. **Redirect to one instance, in workspace mode only.** `--legacy-workspace` keeps today's behavior. Two options:
   - Windows App SDK `AppInstance.FindOrRegisterForKey` with `RedirectActivationToAsync`. The app already uses Windows App SDK APIs (`Microsoft.Windows.Media.Capture`); check that it works for both the packaged and unpackaged builds.
   - A named mutex plus a named pipe.
2. **Forward files and shares.** Forward file paths as they are. Copy a shared bitmap to a temp file first, then forward it as `WorkspaceOpenKind.TemporaryImage`. Bring the target window to the front. A Share activation must still call `ReportCompleted` or `ReportError` in the process Windows activated.
3. **Open every argument,** each through `WorkspaceShell.OpenAsync`.

**Done when:**
- A unit test covers argument handling: every file is opened, and the flags are honored.
- Manual check: with the app running, double-clicking two `.mcm` files opens two tabs in one window.
- Manual check: sharing from Photos while the app is running opens a new tab.
- Manual check: a cold start still works.
- Manual check: the legacy opt-out is unchanged.

These are also V2-05C checks, so record them there as well.

**Touches:** `App.xaml.cs`, `Workspace/WorkspaceShell.xaml.cs`, possibly the package manifest.
**Depends on:** V2-R01 and the user's decision.

### V2-R11 - Add keyboard shortcuts

**Label:** opportunity. One v2 bug: Ctrl+Shift+Z runs Undo.

**Evidence:** `WorkspaceShell.OnHostKeyDown` (`WorkspaceShell.xaml.cs:585-613`) maps only these:

- Ctrl+O, Ctrl+V, Ctrl+S, and Ctrl+Shift+S
- Ctrl+Z and Ctrl+Y
- Ctrl+W

`Key.Z` maps to Undo whatever the Shift state (`:600`). There are no shortcuts for tools, Fit, Actual size, or Export. The editor's own keys are in `EditorSurface.FluentWindow_PreviewKeyDown` (`EditorSurface.xaml.cs:6756` onward):

- Ctrl+C copies.
- Arrow keys nudge.
- Delete deletes.
- Escape cancels.
- Space pans during edge correction and grid straightening.

**Fix:**

1. **Add the modifier shortcuts:**
   - Ctrl+Shift+Z for Redo
   - Ctrl+E for Export
   - Ctrl+0 for Fit
   - Ctrl+1 for Actual size
   - Ctrl+Shift+W for Close All (optional)
2. **Add single-key tool shortcuts.** They apply only with no modifiers, when keyboard focus is not in a `TextBoxBase`, `NumberBox`, or `ComboBox`, and when no menu is open. Suggested map (record the final one):

   | Key | Tool |
   |---|---|
   | H | Pan |
   | D | Distance |
   | A | Angle |
   | R | Rectangle measurement |
   | C | Crop |
   | P | Markup pen |
   | T | Markup text |
   | V | Markup select |

   Don't use Space or the arrow keys.
3. **Show every shortcut** in `InputGestureText` and in the rail tooltips.
4. **Keep the coverage test passing.** `CompactChromeFitsMinimumWidthAndRailTracksTheActiveDocument` checks that every `WorkspaceAction` appears in the menus.

**Done when:**
- Move the key-to-action mapping out of `OnHostKeyDown` into a pure function, and unit-test it. Cover the Shift variations, and check that focus in a text control blocks the tool keys.
- Manual check: each shortcut works and doesn't interfere with typing in markup text or number boxes.

**Touches:** `Workspace/WorkspaceShell.xaml.cs`, `Workspace/WorkspaceShell.xaml`, tests.
**Depends on:** V2-R-T1.

### V2-R12 - Give tool rail icons distinct glyphs and make common tools one click

**Label:** opportunity.

**Evidence:** only Pan and Distance are one click on the rail (`WorkspaceShell.xaml:153-219`). Every other tool sits inside a flyout. These glyphs are each used for more than one tool:

| Glyph | Used for |
|---|---|
| `SelectObjectSkewEdit24` | Perspective (`:166`), Polygon (`:191`) |
| `Circle24` | Circle (`:190`), Add point (`:200`), Ellipse (`:216`) |
| `Pen24` | Freehand length (`:195`), markup Pen (`:209`) |
| `Eyedropper24` | White point (`:177`), Black point (`:178`) |
| `Eraser24` | Object erase (`:179`), markup Eraser (`:211`) |
| `RectangleLandscape24` | measure Rectangle (`:189`), markup Rectangle (`:215`) |
| `Line24` | Draw edge (`:199`), markup Line (`:213`) |
| `SelectObject24` | Local area (`:176`), markup Select (`:208`) |

**Fix:**
1. Give every rail tool a distinct glyph. **Check that each name exists in the `SymbolRegular` enum of WPF-UI 4.3.0 before using it.**
2. Make each group button a split button. Clicking it activates the last tool used in that group and shows that tool's icon; the flyout still lists every choice.
3. Keep `AutomationProperties.Name` and tooltips, and include the shortcuts from V2-R11.

**Done when:**
- No glyph is used twice across the rail's tools.
- The group button reflects the last tool used.
- The rail tracking test is updated; today it checks that the group's `Tag` is "Active".

**Touches:** `Workspace/WorkspaceShell.xaml`, `Workspace/WorkspaceShell.xaml.cs` (`UpdateToolRail`), `Workspace/WorkspaceChrome.xaml`, tests.
**Depends on:** V2-R11 (shared files).

### V2-R13 - Show tool instructions inline

**Label:** opportunity.

**Evidence:** `EditorSurface.UpdateWorkspaceOptionTitle` (`EditorSurface.Workspace.Options.cs:162-184`) puts the step-by-step instructions for Tri-fold, Un-warp, Edge correction, Grid straighten, and Object erase **only** in the `ToolTip` of the options title.

**Fix:**
1. Show the hint as secondary text in the tool options strip, trimmed at narrow widths, or in the status bar while the tool is active.
2. Add hints for the other tools that need gestures: distance, angle, polygon, calibration, crop, and perspective.
3. Set `AutomationProperties.HelpText` on the hint.

**Done when:** each tool's hint is visible without hovering, and the test at the 460 px minimum width still fits.

**Touches:** `EditorSurface.Workspace.Options.cs`, possibly `Workspace/WorkspaceShell.xaml`.
**Depends on:** V2-R-T1.

### V2-R14 - Rework recents

**Label:** v2 regression in labels and thumbnails, plus opportunity.

**Evidence:**
- **Labels.** `WorkspaceStorage.GetRecents` (`WorkspaceStorage.cs:44-74`) labels recovery entries "(recovery)", and `UpdateRecents` labels legacy entries "(legacy recent)" (`WorkspaceShell.File.cs:35-38`). Both are internal jargon.
- **Thumbnails.** Entries saved by v2 have no thumbnail.
- **No way to remove.** Nothing lets the user take an entry off the list.
- **UI-thread cost.** The Recent menu is rebuilt on every open (`:49-60`), and `ReadProjectName` opens every recovery zip on the UI thread.

**Fix:**
1. Move recovered documents to the V2-R03 prompt, or to their own group.
2. Show the file name as the label, with the folder as secondary text.
3. Save a small thumbnail for each v2 entry, for example `Workspace\Recent\<key>.png`, on open and on save.
4. Add "Remove from list". It deletes the record, never the file.
5. Remove duplicate entries between the legacy and v2 lists by normalized path.
6. Load the list off the UI thread.

**Done when:**
- Tests cover order, labels, duplicate removal, and that removing an entry leaves the target file in place.
- A manual check confirms the thumbnails look right.

**Touches:** `Services/WorkspaceStorage.cs`, `Workspace/WorkspaceShell.File.cs`, `Workspace/WorkspaceShell.xaml`.
**Depends on:** V2-R03.

### V2-R15 - Show failures prominently

**Label:** opportunity.

**Evidence:**
- `WorkspaceShell.Report` (`WorkspaceShell.xaml.cs:623-627`) writes successes and failures alike to one small status `TextBlock` (`WorkspaceFeedback`, `WorkspaceShell.xaml:146-148`).
- A failed commit capture instead shows an unthemed `System.Windows.MessageBox` with no owner window (`EditorSurface.Document.cs:254`).

**Fix:**
1. Change it to `Report(message, severity)`. Errors and warnings go to a WPF-UI `InfoBar` or `Snackbar` in the shell, which the user can dismiss and which has `LiveSetting` set for screen readers. Successes stay in the status text.
2. Replace the `MessageBox` with an event the shell handles.
3. Keep English diagnostics in `Trace`.

**Done when:** a test opens a corrupt `.mcm` and finds the error InfoBar visible with Error severity, and no `MessageBox` calls remain in the workspace code paths.

**Touches:** `Workspace/WorkspaceShell.xaml(.cs)`, `EditorSurface.Document.cs`.
**Depends on:** V2-R01.

### V2-R16 - Make Close All close the tabs the user approved

**Label:** v2 behavior, from code.

**Evidence:** `CloseTabsAsync` (`WorkspaceShell.xaml.cs:282-328`) collects approval for every tab before closing any of them. A single Cancel returns false and nothing closes, including tabs the user chose Discard for and tabs that were already saved through the prompt.

**Fix:**
1. For the Close All command, close each tab as soon as it is approved, and stop at the first Cancel.
2. **Decision:** for app shutdown, either keep "Cancel aborts exit and closes nothing", or also close the approved tabs. Record the choice.
3. Keep the existing protections: a busy tab is never torn down, and a failed save keeps its tab.
4. Add a test seam. `CloseTabsAsync` calls the `ContentDialog` directly, so give it an internal `ask` delegate. `ApproveCloseAsync` already accepts one.

**Done when:** a test with three dirty tabs answers Discard, then Cancel. The first tab is closed, and the second and third stay open and dirty.

**Touches:** `Workspace/WorkspaceShell.xaml.cs`, tests.
**Depends on:** V2-R04 (close no longer refused during recovery).

### V2-R17 - Show open progress while another tab is active

**Label:** v2 regression, from code.

**Evidence:** `UpdateStatus` shows "Opening..." only when no tab is active (`WorkspaceShell.xaml.cs:466`). If a tab is already open, a large file loads with no indication at all.

**Fix:** whenever `openRequests > 0`, show a progress indicator and "Opening <name>...", whatever the active tab.

**Done when:** a test starts an open while another tab is active and sees the progress state.

**Touches:** `Workspace/WorkspaceShell.xaml(.cs)`.
**Depends on:** none (small). Coordinate with V2-R15.

---

## P3 - Architecture and cleanup

### V2-R18 - Make the active tool explicit editor state

**Label:** v2 debt. Finishes the intent of [V2-02C](02-editor-extraction.md) and the partial [V2-03B](03-document-lifetime.md).

**Evidence:**
- `EditorSurface.WorkspaceActiveTool` (`EditorSurface.Workspace.cs:404-443`) works out the active tool from boolean flags and from panel visibility. It reads `CropButtonPanel.Visibility`, `ResizeButtonsPanel`, `TransformButtonPanel`, `ThresholdPanel`, and `LocalAdjustmentCheckBox`.
- `HasWorkspaceTransform` (`:341-343`) does the same.
- `RunEditorActionAsync` (`:152-298`) activates tools by setting the legacy `ToggleButton.IsChecked`.
- That contradicts [workspace-design.md, State and command rules](workspace-design.md#state-and-command-rules): "The active tool, selection, and enabled states come from the editor, not from checked buttons or visible panes."
- `EditorSurface.xaml.cs` is still 8,489 lines.

**Fix:** keep every step behavior-preserving, and do one feature family per change, in this order: transforms, image pickers and regions, markup.
1. Add an explicit editor tool state, for example an `EditorTool` enum owned in `EditorSurface.Tools`. Extend the existing `CanvasTool` rather than duplicating it.
2. Set that state in each entry and exit path (`Show*`/`Hide*`/`Toggle*`).
3. Make `WorkspaceActiveTool` and `HasWorkspaceTransform` read the state.
4. Change `RunEditorActionAsync` to call the activation methods directly instead of setting `IsChecked`.
5. Once V2-05E retires the legacy shell, delete the hidden sidebar XAML.

**Done when:**
- A test sends each rail tool action through `RunEditorActionAsync` and checks that `WorkspaceActiveTool.Action == action`, and that Escape returns to Pan.
- `WorkspaceActiveTool` no longer reads any panel `Visibility`.
- The legacy shell still works through its tab adapter.

**Touches:** `EditorSurface.Workspace*.cs`, `EditorSurface.Tools.cs`, `EditorSurface.xaml.cs`.
**Depends on:** V2-R11 through V2-R13, which share files.

### V2-R19 - Remove the docking spike from the test build

**Label:** v2 debt.

**Evidence:**
- `MagickCrop.Tests.csproj` references `spikes/Docking/MagickCrop.DockingSpike.csproj`, and `DockingSpikeTests.cs` (365 lines) tests the spike's own `DockWorkspace`, not production code.
- In [01-docking-spike.md](01-docking-spike.md), V2-01A through V2-01D are still unchecked, while V2-01-T1 is checked.

**Fix:**
1. Update the 01 checklist and handoff so it says which decisions are final.
2. Port any assertions still worth having so they run against the production `WorkspaceDockHost` and `WorkspaceShell`. That includes the version-mismatch and malformed-layout cases, which overlap V2-R01.
3. Remove the spike reference from the test project. Ask the user whether to keep the `spikes/` source or delete it.

**Done when:** the test project builds without the spike, and the production layout tests cover what the spike tests used to.

**Touches:** `MagickCrop.Tests/MagickCrop.Tests.csproj`, `MagickCrop.Tests/DockingSpikeTests.cs`, `docs/v2/01-docking-spike.md`.
**Depends on:** V2-R01.

### V2-R20 - Refresh CLAUDE.md and clear the warning nits

**Label:** cleanup.

**Evidence:**
- `CLAUDE.md`'s architecture section still describes `MainWindow.xaml.cs` and `MainWindow.QuadrilateralHover.cs` as the main window partials. That code now lives in the `EditorSurface.*` partials, hosted by `WorkspaceShell` (v2) or a thin `MainWindow` (legacy). CLAUDE.md doesn't mention the `Workspace/` folder, `EditorDocumentSession`, `WorkspaceDocuments`, or `WorkspaceStorage`.
- The Release build warns:
  - CS0067 at `AngleMeasurementControl.xaml.cs:21` and `DistanceMeasurementControl.xaml.cs:19`: an unused `MeasurementPointMouseMove` event.
  - CS8602 at `DockingSpikeTests.cs:345`.
  - MVVMTK0045 on the `[ObservableProperty]` fields in `MainWindowViewModel`. This analyzer is about WinRT AOT and doesn't apply to WPF, so suppress it in the project, or move to partial properties.

**Fix:**
1. Update CLAUDE.md's Architecture section to describe the shell, session, storage, and editor split, the preview and legacy switches, and the test conventions above.
2. Clear or suppress the warnings.

**Done when:** CLAUDE.md is accurate, and the build has no CS0067 or CS8602 warnings.

**Touches:** `CLAUDE.md`, the files named above.
**Depends on:** do it last, or after V2-R18, so the docs describe the final structure.

### V2-R-T3 - Checkpoint: rerun the V2-04-T2 parity comparison

After the P2 and P3 tasks, repeat [V2-04-T2](04-workspace.md#test-to-know) against the feature inventory. That covers tab switches during a pending transform or slow adjustment, annotated export alignment with a floating pane, and Reset Layout while work is pending. Also check the new shortcuts, the rail, and the recents. Record any intentional differences.

---

## P4 - Needs a decision, or not yet verified

### V2-R21 - Stop generation loss and alpha loss in the working image

**Label:** pre-existing (`main` behaves the same way). Needs a user decision.

**Evidence:**
- **Open converts to JPEG.** In the workspace: `EditorSurface.Document.cs:58-60`, and Reset at `:118-120`. In the legacy path: `OpenImagePath` at `EditorSurface.xaml.cs:1800-1803`, the same as on `main`.
- **Working files are named `.jpg`.** `EditorDocumentSession.AllocateWorkingImage` uses that extension (`:59`).
- **Every image operation encodes JPEG again.** Operations keep the source format through `GetSafeWriteFormat` (`MagickExtensions.cs:21-37`), so a JPEG working image is encoded again on each operation.
- **`.mcm` stores the image as `image.jpg`** (`MagickCropMeasurementPackage.cs:16`).
- **What users see:**
  - PNG transparency is lost on open.
  - Screenshots and line art pick up JPEG artifacts.
  - Every rotate or adjustment loses a little more quality.

**Constraints:**
- The [roadmap](README.md#release-scope) puts a new `.mcm` format out of scope for this release.
- [workspace-design.md](workspace-design.md#data-and-compatibility) says not to infer a format change from the archive member's file extension.

**Options (the user decides):**
- **(a) Keep JPEG** but use a high quality (95 or more) for intermediate files. This is the smallest change, and it still loses some quality.
- **(b) Use a lossless working format within the session** (PNG, TIFF, or MIFF), and encode to JPEG only when writing the `.mcm` or a recovery archive. The archive stays JPEG `image.jpg`, so this is inside v2's scope, and no quality is lost during the session. Transparency is still lost when the project is saved.
- **(c) Store lossless bytes in the archive.** This is a format change and needs proof that v1 can open it. It belongs after v2.

**Done when**, for the option chosen:
- A PNG with alpha displays its transparency in the session.
- Four 90° rotations give pixels identical to the original. This only holds for option (b).
- Saved `.mcm` files still hold JPEG `image.jpg` and pass `V1PackageFixtureTests`.
- The legacy shell is unchanged.

**Touches:** `EditorSurface.Document.cs`, `Services/EditorDocumentSession.cs`, `Models/MeasurementControls/MagickCropMeasurementPackage.cs`, `Helpers/MagickExtensions.cs`.
**Depends on:** V2-R07, which also changes scratch-image allocation.

### V2-R22 - Do a light-theme and high-contrast pass

**Label:** unverified. No screenshots were taken during the review.

**Evidence:**
- **Theme history.** `main` always forced Dark. In v2, `App.OnStartup` still forces Dark (`App.xaml.cs:29`), but `WorkspaceShell.FirstLoad` then applies the system theme and watches for changes (`WorkspaceShell.xaml.cs:74-77`). Under a light system theme, the workspace may therefore flash dark and then switch to light.
- **Editor UI built for dark.** The legacy editor UI now sits inside light-themed panes and the options strip. `EditorSurface.xaml` has 43 hardcoded `Foreground`, `Background`, `Fill`, or `Stroke` values, and the `Controls/*.xaml` files have more.
- **High contrast.** `UpdateDockTheme` turns off AvalonDock theming in high-contrast mode (`:85-86`).

**Fix:**
1. **Capture screenshots** in Light, Dark, and High Contrast of:
   - the welcome screen
   - the tool options strip in each context: Construction, Image, Markup, and the transforms
   - the Measure, Navigator, and Histogram panes, docked and floating
   - the calibration, Save Options, and aspect-ratio dialogs
2. **Replace hardcoded chrome colors** with theme resources (`{ui:ThemeResource ...}` or `DynamicResource`). Leave the overlay colors drawn on the image alone, but check that handles stay visible.
3. **Avoid the startup flash** in the workspace: apply the system theme before the first `Show()`. The legacy shell stays Dark.

**Done when:** the screenshots are listed in the Progress log, no text is unreadable, and there's no dark flash on a light system.

**Touches:** `App.xaml.cs`, `Workspace/WorkspaceShell.xaml.cs`, `EditorSurface.xaml`, `Controls/*.xaml`.
**Depends on:** none. Can run in parallel with P2 if the files don't conflict.

---

## Progress log

Add a row for each task or checkpoint. List the commands run and their results, the fixtures, and the environment (OS build, architecture, display scale for UI checks). Say what was **not** exercised.

**Review-fix batch verification (2026-11-29):** Windows 11 build 26300, ARM64 host, .NET SDK 10.0.404. Native ARM64 Release: **94/94**. x64 Release build: zero errors; **94/94** on the x64 test host under emulation. V1 fixtures and synthetic temporary inputs were used. No interactive app launch, display-scale measurement, packaged activation, or desktop timings/screenshots were performed.

```powershell
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=ARM64 --no-restore --nologo
dotnet build .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=x64 --no-restore --nologo
$env:DOTNET_ROOT_X64 = 'C:\Program Files\dotnet\x64'
dotnet vstest .\MagickCrop.Tests\bin\x64\Release\net10.0-windows10.0.20348.0\MagickCrop.Tests.dll /Platform:x64
```

| Date | ID | Commit | Evidence and decisions | Next unblocked |
|---|---|---|---|---|
| 2026-11-28 | Review | `eb662fe` | Review written. Baseline: 64/64 tests pass (Windows 11 ARM64 26300, .NET SDK 10, `-c Release -p:Platform=ARM64`). Probes confirmed V2-R01 (three escape paths) and V2-R02 (untouched PNG is dirty); the probe file was then deleted. The other findings come from reading the code. | V2-R01 |
| 2026-11-28 | V2-R01 | `9af1126`, `48dbfef` | **Changes:** `IsFileFailure` now also catches `InvalidDataException` and `NotSupportedException`. `RestoreLayout` catches every non-critical exception (critical = OOM, stack overflow, access violation, SEH, insufficient stack, including when wrapped) and still sets `layoutCanAutosave = false`. `ReadProjectName` became `TryReadProjectName`; `GetRecents` skips recovery files that are not zips, have no `image.jpg`, or have unreadable metadata, and leaves them on disk. `HandleShareAsync` also catches `InvalidDataException`, `ArgumentException`, and `JsonException`. `OpenAsync` registers the tab last and unsubscribes on failure, so a failed load leaves no `tabs` entry or handlers (step 6). New `Helpers/UnhandledExceptionPolicy` plus `App` handlers for `DispatcherUnhandledException`, `TaskScheduler.UnobservedTaskException`, and `AppDomain.UnhandledException`, logging to `%LOCALAPPDATA%\MagickCrop\Logs\unhandled-yyyyMMdd.log` and `Trace`. **Decision (last-resort handler):** set `e.Handled = true` only when the workspace shell is in use, a window is visible (otherwise a startup failure would leave an invisible process), the exception is not critical, and there have been no more than 3 failures in 10 seconds (a render-loop storm ends the process). One system `MessageBox` at a time is shown through `BeginInvoke`. It lives in `App`, outside the workspace code paths that V2-R15 covers, because the failure may have broken the shell's dialog host. The unobserved-task and AppDomain handlers only log; they run off the UI thread. **Decision (legacy):** the legacy shell logs, then crashes as it does today. **Commands:** `dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=ARM64`: 72/72 pass (64 existing + 8 new: `CorruptProjectOpenReportsFailureWithoutThrowing`, which covers a non-zip file, a zip with only `metadata.json`, and an existing tab staying active; `UnsupportedLayoutVersionFallsBackWithoutThrowingOrOverwriting`; `LayoutWithoutADocumentAreaFallsBackToLivePanes`; `CorruptRecoveryFileIsSkippedInRecents` in `WorkspaceStorageTests`; and 4 `UnhandledExceptionPolicyTests`). Reran with `--no-restore` on 2026-11-29: 72/72 pass. With the shell, storage, and package fixes stashed, the 4 regression tests fail with the probes' escapes (`Central Directory corrupt.`, `layout version is not supported`, `no document area`), so they catch the regression. Baseline before the change: 64/64 at `ddb5a3d`. Windows 11 ARM64 26300, .NET SDK 10. **Not exercised:** the `App` handlers themselves (registration, dialog, `Handled`); only the policy and log writer are unit-tested. A real launch with a bad layout or recovery file is covered only by component tests of `RestoreLayout` and `GetRecents`, not `FirstLoad`; the launch check stays in V2-R-T1. The failure message is still the status text; the InfoBar is V2-R15. x64 not run. | V2-R02 |
| 2026-11-29 | V2-R02 | `c1fa488` | **Decision:** File-backed photos start clean from the editor's initial projection, without setting `SavedRevision` or `ExplicitSavePath`. Temporary imports and recovery opens stay dirty. Undo can return to the clean photo until the first explicit save replaces the clean checkpoint. **Tests:** `FileBackedPhotoStaysCleanThroughLayoutAndUndo` failed on the initial dirty flag before the fix. After the fix, `dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=ARM64 --no-restore --filter 'FullyQualifiedName~WorkspaceShellTests\|FullyQualifiedName~EditorDocumentSessionTests' --nologo -v:q` passed 29/29 on Windows 11 ARM64 26300, .NET SDK 10. Covers mounting and fitting `calibration-source.png`, no-op flush, closing without a prompt or recovery write, a distance edit and Undo, temporary and recovered inputs, and the first explicit save. **Not exercised:** x64 and a real desktop launch; V2-R-T1 still covers the desktop flow. | V2-R03 |
| 2026-11-29 | V2-R03 | `c1fa488` | Owner locks isolate active recovery. Tests cover live vs. orphaned files, malformed flat recovery, successful save/discard cleanup, failed save and cancel retention, and legacy preservation. Startup Restore All/Choose/Discard/Not now awaits a real crash/restart check. | V2-R-T1 |
| 2026-11-29 | V2-R04 | `c1fa488` | Injected slow recovery tests verify Save and Close wait without disabling the commands. Workspace image ZIP entries are stored; v1 fixture round-trips pass. Opening a new archive in the actual v1 build remains pending. | V2-R-T1 |
| 2026-11-29 | V2-R-T1 | _pending_ | [Data safety and recovery](review-fixes-test-plan.md#1-data-safety-and-recovery-v2-r-t1-and-v2-04-t1) awaits desktop results. | Desktop sign-off |
| 2026-11-29 | V2-R05 | `c1fa488` | `PilotKeepsDistanceHistoryInItsOwnTabAndRestoresOnlyPanes` checks bitmap identity on measurement Undo/Redo; transform history still swaps the image. Image-changing history still decodes synchronously. | V2-R-T2 |
| 2026-11-29 | V2-R06 | `c1fa488` | Commits reuse the serialized projection and skip modifier/navigation and non-edit input where distinguishable. Existing measurement, transform and markup history tests pass. Heavy-project timing is pending. | V2-R-T2 |
| 2026-11-29 | V2-R07 | `c1fa488` | Approved 100-step cap. Tests cover abandoned branches, pending snapshot pins, retained original for package and temporary imports, and stale scratch sweep excluding locked/recent folders. Desktop close-cycle counters pending. | V2-R-T2 |
| 2026-11-29 | V2-R08 | `c1fa488` | Export tests check all four layer combinations and one PNG encoding per repeated layer pair. Large-image estimate timing is pending. | V2-R-T2 |
| 2026-11-29 | V2-R09 | `c1fa488` | Object Erase capability cached once per process. Keep inactive images resident for now; record 1/5/10-tab private bytes and working set before deciding on eviction or release budgets. | V2-R-T2, V2-05B |
| 2026-11-29 | V2-R-T2 | _pending_ | [Resource and timing comparison](review-fixes-test-plan.md#2-resource-and-timing-comparison-v2-r-t2) against `eb662fe` awaits desktop results. | Resource budgets |
| 2026-11-29 | V2-R10 | `c1fa488` | Approved same-user/session forwarding in workspace mode; legacy stays separate. All existing paths, file deduplication, temporary bitmap import, opt-out and a pipe acknowledgment are tested. Explorer, foreground activation and packaged Photos Share await V2-05C. | V2-05C |
| 2026-11-29 | V2-R11 | `c1fa488` | Shortcut mapping tests cover Shift variants, number-row/numpad zoom, and focus/menu guards. Real keyboard focus and Windows input await the desktop pass. | V2-R-T3 |
| 2026-11-29 | V2-R12 | `c1fa488` | Mounted rail test checks distinct leaf glyphs, active-tab indication, last-used action, and primary-button command binding. Pointer/keyboard use of the split controls remains in the desktop pass. | V2-R-T3 |
| 2026-11-29 | V2-R13 | `c1fa488` | Inline hints and automation help, with calibration instructions in the dialog. Mounted 460-DIP compact options test passes; visual trimming awaits the desktop pass. | V2-R-T3 |
| 2026-11-29 | V2-R14 | `c1fa488` | Off-thread recent file loading, normalized deduplication, filename/folder labels, frozen thumbnails, and removal without touching the file or legacy index are tested. Thumbnail appearance awaits the desktop pass. | V2-R-T3 |
| 2026-11-29 | V2-R15 | `c1fa488` | The corrupt-project test checks a dismissible Error InfoBar. Workspace validation and editor notices route to the shell; legacy dialogs and the app's last-resort failure route are retained. | V2-R-T3 |
| 2026-11-29 | V2-R16 | `c1fa488` | Approved: Close All removes approved tabs as it goes; Cancel during app exit leaves all open. Three-dirty-tab tests cover both choices with Discard then Cancel. | V2-R-T3 |
| 2026-11-29 | V2-R17 | `c1fa488` | Tests check the named, indeterminate open progress with an existing active tab and its removal after completion. | V2-R-T3 |
| 2026-11-29 | V2-R18 | `c1fa488` | Transform geometry, picker/region and markup state is editor-owned; legacy controls adapt to the same entry points. Tests exercise rail modes and Escape. Legacy sidebar stays until V2-05E. | V2-R-T3 |
| 2026-11-29 | V2-R19 | `db0ba09` | User approved deleting the spike. The production-only test graph passes; production tests cover docking order, async close, pane restore and malformed/version fallback. | V2-R-T3 |
| 2026-11-29 | V2-R20 | `bb5e90f` | Architecture and test commands refreshed; neither platform build reported CS0067, CS8602 or MVVMTK0045. Unrelated existing warnings remain. | V2-R-T3 |
| 2026-11-29 | V2-R-T3 | _pending_ | [Workflow parity and workspace UX](review-fixes-test-plan.md#3-workflow-parity-and-workspace-ux-v2-r-t3-and-v2-04-t2) awaits desktop results. | V2-04-T2 |
| 2026-11-29 | V2-R21 | `c1fa488` | Approved lossless session images, JPEG archives. Tests compare alpha and decoded pixels through four rotations and Reset, verify the JPEG signature, and exercise v1 round-trips. Legacy archive writing is unchanged. | V2-R-T3 |
| 2026-12-09 | Suite | `9e0f37c` + test fix | `dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=x64`: 286/287 on Windows 11 x64 build, .NET SDK 10. The one failure, `LegacyEdgeExtensionUndoRestoresTheOriginalLayoutAndMeasurements`, threw `IOException` deleting a scratch PNG in its own `finally`; it passed alone. Cleanup now retries through `DeleteWhenReleased`. Full rerun after the fix: 287/287 (one run; the flake was not reproduced either way, so this is not proof it is gone). R03 and R04 code re-read against their specs and match; their desktop checks are still open. 36 commits since `c1fa488` (edge extension, whiteboard ink, aspect picker, perspective outline) are not covered by this log or the 05 matrix. | V2-R-T1 |
| 2026-12-09 | Suite rerun | `9e0f37c` + uncommitted tests | x64 Release build: 0 errors, only NuGet warnings (no CS0067, CS8602, MVVMTK0045). `CompatibilityMatrixTests` 3/3. `LegacyEdgeExtensionUndoRestoresTheOriginalLayoutAndMeasurements` passed 10/10 in isolation. Full suite 290/290 on two consecutive runs, none skipped. No flake seen in 12 runs of the full suite or the isolated test combined. Desktop and installed-build items remain open. | V2-R-T1 |
| 2026-11-29 | V2-R22 | `c1fa488` | Workspace theme applied before first Show; docked Navigator and Histogram chrome uses theme resources. Legacy startup remains Dark. Screenshots, contrast and startup flash checks are pending. | V2-05B |
