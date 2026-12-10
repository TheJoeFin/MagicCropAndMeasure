using MagickCrop.Models.MeasurementControls;
using MagickCrop.Services;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;

namespace MagickCrop.Tests;

/// <summary>V2-05A: gaps in the compatibility and isolation matrix that the other suites do not pin down.</summary>
[TestClass]
[DoNotParallelize]
public sealed class CompatibilityMatrixTests
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");

    [TestMethod]
    public async Task CalibrationOnlyEditDuringASaveStaysDirtyAndIsNotInTheSavedFile()
    {
        using var scratch = new Scratch();
        await using var session = new EditorDocumentSession(Fixture, "Plan", Fixture);
        var package = Open(session);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string destination = Path.Combine(scratch.Path, "saved.mcm");
        double savedScale = session.Snapshot.Scale;
        string savedUnits = session.Snapshot.Units;

        var save = session.SaveAsync(destination, recovery: false, async (captured, path) =>
        {
            await release.Task;
            captured.CreatePackage().WriteArchive(path);
        });
        try
        {
            package.Measurements.GlobalScaleFactor = savedScale * 2;
            Assert.IsTrue(session.Commit(package), "A scale-only change is still an edit.");
        }
        finally
        {
            release.SetResult();
        }
        await save;

        Assert.IsTrue(session.IsDirty);
        var reloaded = MagickCropMeasurementPackage.ReadArchive(destination, session.AllocateWorkingImage());
        Assert.AreEqual(savedScale, reloaded.Measurements.GlobalScaleFactor);
        Assert.AreEqual(savedUnits, reloaded.Measurements.GlobalUnits);
        Assert.AreEqual(savedScale, session.MoveHistory(forward: false)!.Scale);
        Assert.IsFalse(session.IsDirty, "Undoing back to the saved calibration is clean again.");
    }

    [TestMethod]
    public async Task CopiedProjectsWithTheSameProjectIdKeepSeparateRecoveryFiles()
    {
        using var scratch = new Scratch();
        string copy = Path.Combine(scratch.Path, "copy.mcm");
        File.Copy(Fixture, copy);
        string root = Path.Combine(scratch.Path, "workspace");
        var owner = new WorkspaceStorage(root);
        var first = new EditorDocumentSession(Fixture, "Plan", Fixture);
        var second = new EditorDocumentSession(copy, "Plan", copy);
        try
        {
            var firstEdit = Open(first);
            var secondEdit = Open(second);
            Assert.AreEqual(firstEdit.Metadata.ProjectId, secondEdit.Metadata.ProjectId,
                "The copy must carry the same project ID for this case to mean anything.");
            firstEdit.Measurements.GlobalUnits = "cm";
            secondEdit.Measurements.GlobalUnits = "in";
            first.Commit(firstEdit);
            second.Commit(secondEdit);

            await owner.RecoverAsync(first);
            await owner.RecoverAsync(second);
            string firstRecovery = owner.RecoveryPath(first);
            string secondRecovery = owner.RecoveryPath(second);
            Assert.AreNotEqual(firstRecovery, secondRecovery);
            Assert.AreEqual("cm", MagickCropMeasurementPackage.ReadArchive(firstRecovery, first.AllocateWorkingImage()).Measurements.GlobalUnits);
            Assert.AreEqual("in", MagickCropMeasurementPackage.ReadArchive(secondRecovery, first.AllocateWorkingImage()).Measurements.GlobalUnits);

            owner.ForgetRecovery(first);
            Assert.IsFalse(File.Exists(firstRecovery));
            Assert.IsTrue(File.Exists(secondRecovery), "Forgetting one copy must not remove its sibling's recovery.");

            owner.Dispose();
            using var observer = new WorkspaceStorage(root);
            Assert.AreEqual(secondRecovery, observer.GetOrphanedRecoveries().Single().Path);
        }
        finally
        {
            owner.Dispose();
            await first.DisposeAsync();
            await second.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task WorkspaceSaveOfTheResizedFixtureLoadsThroughTheV1Reader()
    {
        using var scratch = new Scratch();
        string destination = Path.Combine(scratch.Path, "v2-save.mcm");
        await using var session = new EditorDocumentSession(Fixture, "Plan", Fixture);
        var package = Open(session);
        package.Measurements.GlobalUnits = "cm";
        Assert.IsTrue(session.Commit(package));
        await session.SaveAsync(destination, recovery: false);

        using (ZipArchive archive = ZipFile.OpenRead(destination))
        {
            CollectionAssert.AreEquivalent(new[] { "metadata.json", "measurements.json", "image.jpg" },
                archive.Entries.Select(entry => entry.FullName).ToArray());
            using var stream = archive.GetEntry("image.jpg")!.Open();
            byte[] signature = new byte[3];
            stream.ReadExactly(signature);
            CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD8, 0xFF }, signature);
        }

        // The v1 loader is the one the legacy shell uses; it writes its scratch image under TMP.
        string? previous = Environment.GetEnvironmentVariable("TMP");
        string loaderScratch = Directory.CreateDirectory(Path.Combine(scratch.Path, "v1-loader")).FullName;
        try
        {
            Environment.SetEnvironmentVariable("TMP", loaderScratch);
            var v1 = MagickCropMeasurementPackage.LoadFromFileAsync(destination);
            Assert.IsNotNull(v1);
            Assert.AreEqual(1, v1.Metadata.FormatVersion);
            Assert.AreEqual(new Size(497, 257), v1.Metadata.CurrentImageSize);
            Assert.AreEqual(Stretch.Fill, v1.Metadata.ImageStretch);
            Assert.AreEqual("cm", v1.Measurements.GlobalUnits);
            Assert.AreEqual(0.25, v1.Measurements.GlobalScaleFactor);
            Assert.HasCount(2, v1.Measurements.DistanceMeasurements);
            Assert.HasCount(1, v1.Measurements.RectangleMeasurements);
            Assert.HasCount(1, v1.Measurements.Constructions);
            Assert.HasCount(1, v1.Measurements.InkStrokes);
            Assert.HasCount(1, v1.Measurements.MarkupShapes);
            Assert.HasCount(1, v1.Measurements.MarkupTexts);
            Assert.HasCount(1, v1.Measurements.MarkupStrokes);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TMP", previous);
        }
    }

    private static MagickCropMeasurementPackage Open(EditorDocumentSession session)
    {
        var package = MagickCropMeasurementPackage.ReadArchive(Fixture, session.AllocateWorkingImage());
        session.Initialize(package, EditorDocumentSession.InitialState.SavedProject);
        return package;
    }

    private sealed class Scratch : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("MagickCrop-Compat-").FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
