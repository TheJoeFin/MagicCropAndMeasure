using MagickCrop.Models;
using MagickCrop.Helpers;
using MagickCrop.Models.MeasurementControls;
using MagickCrop.Services;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace MagickCrop.Tests;

[TestClass]
public sealed class EditorDocumentSessionTests
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");

    [TestMethod]
    public async Task DetachedSnapshotKeepsEveryV1LayerAndUsesTheSavedBasis()
    {
        await using var session = new EditorDocumentSession(Fixture, "Plan", Fixture);
        var original = OpenFixture(session);
        var captured = session.Snapshot;
        var geometry = captured.CreatePackage().Measurements;
        original.Measurements.DistanceMeasurements.Clear();
        original.Measurements.Constructions.Clear();
        original.Measurements.MarkupStrokes.Clear();

        Assert.AreEqual(new Size(497, 257), captured.Basis.GridSize);
        var start = geometry.DistanceMeasurements[0].StartPosition;
        Assert.AreEqual(new Point(80, 60), EditorCoordinateBasis.ToImagePixels(start,
            new Rect(0, 0, 480, 240), new Size(640, 360)));
        Assert.AreEqual(("mm", 0.25), (captured.Units, captured.Scale));
        Assert.HasCount(2, captured.CreatePackage().Measurements.DistanceMeasurements);
        Assert.HasCount(1, captured.CreatePackage().Measurements.Constructions);
        Assert.HasCount(1, captured.CreatePackage().Measurements.InkStrokes);
        Assert.HasCount(1, captured.CreatePackage().Measurements.MarkupStrokes);
        Assert.IsFalse(session.IsDirty);
    }

    [TestMethod]
    public async Task OlderSaveAndTwoDocumentHistoriesStayIndependent()
    {
        await using var first = new EditorDocumentSession(Fixture, "Plan", Fixture);
        await using var second = new EditorDocumentSession(null, "Plan", null);
        var edit = OpenFixture(first);
        OpenFixture(second);
        var progress = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string destination = Path.ChangeExtension(first.AllocateWorkingImage(), ".mcm");
        long savedRevision = first.Revision;

        try
        {
            var save = first.SaveAsync(destination, recovery: false, async (captured, path) =>
            {
                await progress.Task;
                captured.CreatePackage().WriteArchive(path);
            });
            var imageRevision = first.ImageRevision;
            edit.Measurements.GlobalUnits = "cm";
            Assert.IsTrue(first.Commit(edit));
            progress.SetResult();
            await save;

            var reloaded = MagickCropMeasurementPackage.ReadArchive(destination, second.AllocateWorkingImage());
            Assert.AreEqual("mm", reloaded.Measurements.GlobalUnits);
            Assert.AreEqual(savedRevision, first.SavedRevision);
            Assert.AreEqual(imageRevision, first.ImageRevision);
            Assert.IsTrue(first.IsDirty);
            Assert.AreEqual("mm", second.Snapshot.Units);
            Assert.IsFalse(second.CanUndo);
            Assert.AreEqual("mm", first.MoveHistory(forward: false)!.Units);
            Assert.IsFalse(first.IsDirty);
            Assert.AreEqual("cm", first.MoveHistory(forward: true)!.Units);
            Assert.IsTrue(first.IsDirty);
        }
        finally
        {
            progress.TrySetResult();
            File.Delete(destination);
        }
    }

    [TestMethod]
    public async Task FirstSaveSupersedesImportedImageCheckpoint()
    {
        using var scratch = new ScratchDirectory();
        string photo = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-source.png");
        await using var session = new EditorDocumentSession(photo, "Photo", null);
        var package = new MagickCropMeasurementPackage { ImagePath = photo };
        session.Initialize(package, EditorDocumentSession.InitialState.CleanImage);
        Assert.IsNull(session.SavedRevision);

        package.Measurements.GlobalUnits = "cm";
        Assert.IsTrue(session.Commit(package));
        long revision = session.Revision;
        string destination = Path.Combine(scratch.Path, "edit.mcm");
        await session.SaveAsync(destination, recovery: false);
        Assert.AreEqual(revision, session.SavedRevision);
        Assert.AreEqual(destination, session.ExplicitSavePath);
        Assert.IsFalse(session.IsDirty);

        Assert.AreEqual("pixels", session.MoveHistory(forward: false)!.Units);
        Assert.IsTrue(session.IsDirty);
        Assert.AreEqual("cm", session.MoveHistory(forward: true)!.Units);
        Assert.IsFalse(session.IsDirty);
    }

    [TestMethod]
    public async Task ReplacementFailurePreservesManualAndRecoveryArchives()
    {
        using var scratch = new ScratchDirectory();
        await using var session = new EditorDocumentSession(Fixture, "Plan", Fixture);
        var edit = OpenFixture(session);
        string explicitSave = Path.Combine(scratch.Path, "edit.mcm");
        string recovery = Path.Combine(scratch.Path, $"{session.RecoverySlot}.mcm");
        await session.SaveAsync(explicitSave, recovery: false);
        edit.Measurements.GlobalUnits = "cm";
        session.Commit(edit);
        await session.SaveAsync(recovery, recovery: true);
        long? savedRevision = session.SavedRevision;
        long? recoveryRevision = session.RecoveryRevision;
        edit.Measurements.GlobalUnits = "in";
        session.Commit(edit);

        Func<EditorDocumentSnapshot, string, Task> failReplace = (snapshot, path) =>
        {
            snapshot.CreatePackage().WriteArchive(path, (_, _) => throw new IOException("Replacement failed."));
            return Task.CompletedTask;
        };
        await Assert.ThrowsExactlyAsync<IOException>(() => session.SaveAsync(explicitSave, recovery: false, failReplace));
        await Assert.ThrowsExactlyAsync<IOException>(() => session.SaveAsync(recovery, recovery: true, failReplace));

        Assert.AreEqual("mm", MagickCropMeasurementPackage.ReadArchive(explicitSave, session.AllocateWorkingImage()).Measurements.GlobalUnits);
        Assert.AreEqual("cm", MagickCropMeasurementPackage.ReadArchive(recovery, session.AllocateWorkingImage()).Measurements.GlobalUnits);
        Assert.AreEqual(savedRevision, session.SavedRevision);
        Assert.AreEqual(recoveryRevision, session.RecoveryRevision);
        Assert.IsTrue(session.IsDirty);
        Assert.IsTrue(session.NeedsRecovery);
        Assert.HasCount(2, Directory.GetFiles(scratch.Path));
    }

    [TestMethod]
    public async Task ClosingWaitsForAPendingSnapshotWithoutRemovingAnotherDocumentsFile()
    {
        var first = new EditorDocumentSession(Fixture, "Plan", Fixture);
        await using var second = new EditorDocumentSession(null, "Plan", null);
        string firstImage = OpenFixture(first).ImagePath!;
        string secondImage = OpenFixture(second).ImagePath!;
        var progress = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var export = first.RunSnapshotOperationAsync(async captured =>
        {
            await progress.Task;
            Assert.IsTrue(File.Exists(captured.ImagePath));
        });

        var close = first.DisposeAsync().AsTask();
        Assert.IsFalse(close.IsCompleted);
        Assert.IsTrue(File.Exists(firstImage));
        progress.SetResult();
        await export;
        await close;
        Assert.IsFalse(File.Exists(firstImage));
        Assert.IsTrue(File.Exists(secondImage));
        Assert.IsTrue(File.Exists(Fixture));
    }

    [TestMethod]
    public async Task DuplicatePathsActivateButCopiedProjectsAndFailedOpensAreIndependent()
    {
        using var scratch = new ScratchDirectory();
        string copy = Path.Combine(scratch.Path, "copy.mcm");
        File.Copy(Fixture, copy);
        var workspace = new WorkspaceDocuments();
        var first = await workspace.OpenAsync(Fixture, WorkspaceOpenKind.File, Load);
        var repeated = await workspace.OpenAsync(Fixture.ToUpperInvariant(), WorkspaceOpenKind.File, Load);
        var second = await workspace.OpenAsync(copy, WorkspaceOpenKind.File, Load);
        try
        {
            Assert.AreSame(first, repeated);
            Assert.AreNotEqual(first.Id, second.Id);
            Assert.AreNotEqual(first.RecoverySlot, second.RecoverySlot);
            Assert.IsFalse(workspace.CanSaveTo(first, copy));
            await Assert.ThrowsExactlyAsync<FileNotFoundException>(() =>
                workspace.OpenAsync(Path.Combine(scratch.Path, "missing.mcm"), WorkspaceOpenKind.File, Load));

            var edit = first.Snapshot.CreatePackage();
            edit.Measurements.GlobalUnits = "cm";
            first.Commit(edit);
            Assert.IsFalse(await WorkspaceDocuments.ApproveCloseAsync(first,
                () => Task.FromResult(WorkspaceCloseChoice.Cancel), () => Task.FromResult(true)));
            Assert.IsFalse(await WorkspaceDocuments.ApproveCloseAsync(first,
                () => Task.FromResult(WorkspaceCloseChoice.Save), () => Task.FromResult(false)));
            Assert.HasCount(2, workspace.Sessions);
            Assert.AreEqual("cm", first.Snapshot.Units);
            Assert.AreEqual("mm", second.Snapshot.Units);
        }
        finally
        {
            await workspace.RemoveAsync(first);
            await workspace.RemoveAsync(second);
        }

        static Task Load(EditorDocumentSession target, string path, bool isProject)
        {
            Assert.IsTrue(isProject);
            target.Initialize(MagickCropMeasurementPackage.ReadArchive(path, target.AllocateWorkingImage()),
                EditorDocumentSession.InitialState.SavedProject);
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public async Task SaveAsReservesItsPathAndRecoveryDoesNotAdvanceTheExplicitCheckpoint()
    {
        using var scratch = new ScratchDirectory();
        string copy = Path.Combine(scratch.Path, "copy.mcm");
        string destination = Path.Combine(scratch.Path, "saved.mcm");
        File.Copy(Fixture, copy);
        using var storage = new WorkspaceStorage(scratch.Path);
        var workspace = new WorkspaceDocuments();
        var first = await workspace.OpenAsync(Fixture, WorkspaceOpenKind.File, Load);
        var second = await workspace.OpenAsync(copy, WorkspaceOpenKind.File, Load);
        var releaseWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? pendingWrite = null;
        try
        {
            var edit = first.Snapshot.CreatePackage();
            edit.Measurements.GlobalUnits = "cm";
            first.Commit(edit);
            await storage.RecoverAsync(first);
            string recovery = storage.RecoveryPath(first);
            Assert.AreEqual("cm", MagickCropMeasurementPackage.ReadArchive(recovery, second.AllocateWorkingImage()).Measurements.GlobalUnits);
            Assert.IsTrue(first.IsDirty);
            Assert.AreEqual("mm", second.Snapshot.Units);

            pendingWrite = workspace.SaveAsync(first, destination, async (captured, path) =>
            {
                await releaseWrite.Task;
                captured.CreatePackage().WriteArchive(path);
            });
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => workspace.SaveAsync(second, destination));
            await Assert.ThrowsExactlyAsync<IOException>(() => workspace.OpenAsync(destination, WorkspaceOpenKind.File, Load));
            releaseWrite.SetResult();
            await pendingWrite;
            Assert.AreSame(first, await workspace.OpenAsync(destination, WorkspaceOpenKind.File, Load));
            Assert.IsFalse(first.IsDirty);
            storage.ForgetRecovery(first);
            Assert.IsFalse(File.Exists(recovery));
            Assert.IsTrue(File.Exists(destination));
        }
        finally
        {
            releaseWrite.TrySetResult();
            if (pendingWrite is not null)
                await pendingWrite;
            await workspace.RemoveAsync(first);
            await workspace.RemoveAsync(second);
        }

        static Task Load(EditorDocumentSession target, string path, bool isProject)
        {
            Assert.IsTrue(isProject);
            target.Initialize(MagickCropMeasurementPackage.ReadArchive(path, target.AllocateWorkingImage()),
                EditorDocumentSession.InitialState.SavedProject);
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public void AnnotatedSnapshotRendersAllFourLayerCombinationsWithoutMountingAnEditor()
    {
        WpfTestDispatcher.Run(async () =>
        {
            await using var session = new EditorDocumentSession(Fixture, "Plan", Fixture);
            OpenFixture(session);
            var snapshot = session.Snapshot;
            byte[][] renders = [
                Pixels(EditorSurface.RenderDocumentSnapshot(snapshot, 640, 360, markup: false, measurements: false)),
                Pixels(EditorSurface.RenderDocumentSnapshot(snapshot, 640, 360, markup: false, measurements: true)),
                Pixels(EditorSurface.RenderDocumentSnapshot(snapshot, 640, 360, markup: true, measurements: false)),
                Pixels(EditorSurface.RenderDocumentSnapshot(snapshot, 640, 360, markup: true, measurements: true))
            ];
            for (int first = 0; first < renders.Length; first++)
                for (int second = first + 1; second < renders.Length; second++)
                    Assert.IsFalse(renders[first].AsSpan().SequenceEqual(renders[second]));

            Assert.IsFalse(session.IsDirty);
            Assert.AreSame(snapshot, session.Snapshot);
        });

        static byte[] Pixels(BitmapSource bitmap)
        {
            Assert.AreEqual((640, 360), (bitmap.PixelWidth, bitmap.PixelHeight));
            int stride = bitmap.PixelWidth * 4;
            byte[] data = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(data, stride, 0);
            return data;
        }
    }

    [TestMethod]
    public void AnnotatedExportReusesTheEncodedRenderForTheSameLayers()
    {
        WpfTestDispatcher.Run(async () =>
        {
            await using var session = new EditorDocumentSession(Fixture, "Plan", Fixture);
            OpenFixture(session);
            int renders = 0;
            var cache = new AnnotatedExportCache((markup, measurements) =>
            {
                renders++;
                return EditorSurface.RenderDocumentSnapshot(session.Snapshot, 640, 360, markup, measurements);
            });
            byte[] markup = await cache.GetPngAsync(markup: true, measurements: false);
            byte[] both = await cache.GetPngAsync(markup: true, measurements: true);
            Assert.AreSame(markup, await cache.GetPngAsync(markup: true, measurements: false));
            Assert.AreSame(both, await cache.GetPngAsync(markup: true, measurements: true));
            Assert.IsFalse(markup.AsSpan().SequenceEqual(both));
            Assert.AreEqual(2, renders);
        });
    }

    [TestMethod]
    public async Task HistoryCapReclaimsOldImagesButKeepsOriginalAndPendingSnapshot()
    {
        await using var session = new EditorDocumentSession(null, "Photo", null);
        string original = session.AllocateWorkingImage();
        File.WriteAllText(original, "original");
        var package = new MagickCropMeasurementPackage { ImagePath = original };
        session.Initialize(package, EditorDocumentSession.InitialState.Unsaved);
        session.RetainEditorImages(null, null, original);

        string old = CommitImage();
        string abandoned = CommitImage();
        Assert.AreEqual(old, session.MoveHistory(false)!.ImagePath);
        string branch = CommitImage();
        Assert.IsFalse(File.Exists(abandoned));
        Assert.IsTrue(File.Exists(old));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task operation = session.RunSnapshotOperationAsync(_ => release.Task);
        try
        {
            for (int i = 0; i <= EditorDocumentSession.HistoryLimit; i++)
                CommitImage();
            Assert.IsFalse(File.Exists(old));
            Assert.IsTrue(File.Exists(branch));
            Assert.IsTrue(File.Exists(original));
            for (int i = 0; i < EditorDocumentSession.HistoryLimit; i++)
                Assert.IsNotNull(session.MoveHistory(false));
            Assert.IsNull(session.MoveHistory(false));
        }
        finally
        {
            release.TrySetResult();
            await operation;
        }
        Assert.IsFalse(File.Exists(branch));
        Assert.IsTrue(File.Exists(original));

        string CommitImage()
        {
            string path = session.AllocateWorkingImage();
            File.WriteAllText(path, path);
            package.ImagePath = path;
            Assert.IsTrue(session.Commit(package));
            return path;
        }
    }

    [TestMethod]
    public void ScratchSweepSkipsRecentAndOwnedDirectories()
    {
        using var root = new ScratchDirectory();
        string abandoned = Create("MagickCrop-Editor-old");
        File.WriteAllText(Path.Combine(abandoned, "image.png"), "scratch");
        string live = Create("MagickCrop-Editor-live");
        using var owner = WorkspaceFileOwnership.Create(live);
        string recent = Create("MagickCrop-Editor-recent");
        string unrelated = Create("unrelated-old");
        var now = DateTime.UtcNow;
        foreach (string directory in new[] { abandoned, live, unrelated })
            Directory.SetLastWriteTimeUtc(directory, now.AddHours(-25));

        EditorDocumentSession.SweepAbandonedScratch(root.Path, now);
        Assert.IsFalse(Directory.Exists(abandoned));
        Assert.IsTrue(Directory.Exists(live));
        Assert.IsTrue(Directory.Exists(recent));
        Assert.IsTrue(Directory.Exists(unrelated));

        string Create(string name) => Directory.CreateDirectory(Path.Combine(root.Path, name)).FullName;
    }

    private static MagickCropMeasurementPackage OpenFixture(EditorDocumentSession session)
    {
        var package = MagickCropMeasurementPackage.ReadArchive(Fixture, session.AllocateWorkingImage());
        session.Initialize(package, EditorDocumentSession.InitialState.SavedProject);
        return package;
    }

    private sealed class ScratchDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("MagickCrop-SessionTest-").FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
